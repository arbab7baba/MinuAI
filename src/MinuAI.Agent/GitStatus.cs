using System.Diagnostics;

namespace MinuAI.Agent;

public sealed record GitEntry(string Code, string Path);

public sealed record GitBranch(string Name, bool Current);

public sealed record GitCommandResult(bool Available, bool Ok, string Output, string Error);

/// <summary>
/// Wraps common local git operations using ArgumentList (no shell injection).
/// When git is not installed, callers receive Available=false and a clear error code
/// instead of an exception.
/// </summary>
public static class GitStatus
{
    public static async Task<(bool Available, string Branch, List<GitEntry> Entries, string Error)>
        ReadAsync(string root, CancellationToken ct)
    {
        var result = await RunAsync(root, new[] { "status", "--porcelain=v1", "-b" }, ct, 10);
        if (!result.Available)
            return (false, "", new List<GitEntry>(), result.Error);
        if (!result.Ok)
            return (true, "", new List<GitEntry>(), result.Error);

        var (branch, entries) = Parse(result.Output);
        return (true, branch, entries, "");
    }

    public static Task<GitCommandResult> DiffAsync(
        string root, string? path, bool staged, CancellationToken ct)
    {
        var args = new List<string> { "diff" };
        if (staged) args.Add("--staged");
        if (!string.IsNullOrWhiteSpace(path))
        {
            if (!IsSafeRelativePath(path))
                return Task.FromResult(new GitCommandResult(true, false, "", "invalid_path"));
            args.Add("--");
            args.Add(path.Trim());
        }
        return RunAsync(root, args, ct, 15);
    }

    public static async Task<(bool Available, List<GitBranch> Branches, string Error)>
        BranchesAsync(string root, CancellationToken ct)
    {
        var result = await RunAsync(
            root,
            new[] { "branch", "--format=%(refname:short)\t%(HEAD)" },
            ct,
            10);
        if (!result.Available)
            return (false, new List<GitBranch>(), result.Error);
        if (!result.Ok)
            return (true, new List<GitBranch>(), result.Error);

        var branches = new List<GitBranch>();
        foreach (var raw in result.Output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            var tab = line.IndexOf('\t');
            if (tab < 0)
            {
                branches.Add(new GitBranch(line.Trim(), false));
                continue;
            }
            var name = line[..tab].Trim();
            var head = line[(tab + 1)..].Trim();
            if (name.Length > 0)
                branches.Add(new GitBranch(name, head == "*"));
        }
        return (true, branches, "");
    }

    public static Task<GitCommandResult> CheckoutAsync(
        string root, string branch, bool create, CancellationToken ct)
    {
        if (!IsValidBranchName(branch))
            return Task.FromResult(new GitCommandResult(true, false, "", "invalid_branch_name"));

        var args = create
            ? new[] { "checkout", "-b", branch.Trim() }
            : new[] { "checkout", branch.Trim() };
        return RunAsync(root, args, ct, 15);
    }

    public static async Task<GitCommandResult> CommitAsync(
        string root,
        string message,
        IReadOnlyList<string>? paths,
        bool stageAll,
        CancellationToken ct)
    {
        var cleanMessage = (message ?? "").Trim();
        if (cleanMessage.Length == 0)
            return new GitCommandResult(true, false, "", "commit_message_required");

        if (paths is { Count: > 0 })
        {
            foreach (var p in paths)
            {
                if (!IsSafeRelativePath(p))
                    return new GitCommandResult(true, false, "", "invalid_path");
            }
            var addArgs = new List<string> { "add", "--" };
            addArgs.AddRange(paths.Select(p => p.Trim()));
            var add = await RunAsync(root, addArgs, ct, 15);
            if (!add.Available || !add.Ok) return add;
        }
        else if (stageAll)
        {
            var add = await RunAsync(root, new[] { "add", "-A" }, ct, 15);
            if (!add.Available || !add.Ok) return add;
        }

        return await RunAsync(root, new[] { "commit", "-m", cleanMessage }, ct, 20);
    }

    public static Task<GitCommandResult> RestoreAsync(
        string root, string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path) || !IsSafeRelativePath(path))
            return Task.FromResult(new GitCommandResult(true, false, "", "invalid_path"));

        return RunAsync(root, new[] { "restore", "--", path.Trim() }, ct, 15);
    }

    public static bool IsValidBranchName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var trimmed = name.Trim();
        if (trimmed.Length > 120) return false;
        if (trimmed.StartsWith('-') || trimmed.StartsWith('/') || trimmed.EndsWith('/')) return false;
        if (trimmed.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) return false;
        if (trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains("@{", StringComparison.Ordinal) ||
            trimmed.Contains("//", StringComparison.Ordinal))
            return false;

        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch)) return false;
            if (ch is '~' or '^' or ':' or '?' or '*' or '[' or '\\') return false;
        }
        return true;
    }

    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var trimmed = path.Trim();
        if (trimmed.StartsWith('-') || Path.IsPathRooted(trimmed)) return false;
        var normalized = trimmed.Replace('\\', '/');
        if (normalized.Contains('\0')) return false;
        foreach (var segment in normalized.Split('/'))
        {
            if (segment == "..") return false;
        }
        return true;
    }

    private static async Task<GitCommandResult> RunAsync(
        string root, IReadOnlyList<string> args, CancellationToken ct, int timeoutSeconds)
    {
        var start = new ProcessStartInfo("git", "")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(root);
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(start);
            if (process is null)
                return new GitCommandResult(false, false, "", "git_unavailable");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return new GitCommandResult(true, false, "", "git_timeout");
            }

            var text = await stdout;
            var error = (await stderr).Trim();
            if (process.ExitCode != 0)
                return new GitCommandResult(
                    true,
                    false,
                    text,
                    error.Length > 0 ? error : "git_exit_" + process.ExitCode);

            return new GitCommandResult(true, true, text, "");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new GitCommandResult(false, false, "", "git_not_installed");
        }
        catch (Exception ex)
        {
            return new GitCommandResult(false, false, "", ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>Parses porcelain v1 output into a branch name and file entries.</summary>
    public static (string Branch, List<GitEntry> Entries) Parse(string porcelain)
    {
        var branch = "";
        var entries = new List<GitEntry>();
        foreach (var raw in porcelain.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                var rest = line[3..];
                var cut = rest.IndexOf("...", StringComparison.Ordinal);
                if (cut < 0) cut = rest.IndexOf(' ');
                branch = cut < 0 ? rest : rest[..cut];
                if (branch.StartsWith("No commits yet on ", StringComparison.Ordinal))
                    branch = branch["No commits yet on ".Length..];
                continue;
            }
            if (line.Length < 4) continue;
            var code = line[..2].Trim();
            var path = line[3..].Trim();
            var arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0) path = path[(arrow + 4)..];
            if (path.Length == 0) continue;
            entries.Add(new GitEntry(code.Length == 0 ? "??" : code, path));
        }
        return (branch, entries);
    }
}
