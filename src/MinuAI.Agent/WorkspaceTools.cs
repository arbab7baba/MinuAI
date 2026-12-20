using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Core.Gateway;

namespace MinuAI.Agent;

public sealed record ToolOutcome(
    bool Ok, string Text, string? ImageDataUrl = null,
    string? ChangeId = null, string? Path = null);

/// <summary>
/// The file and shell tools the agent may call. Every call is appended to an
/// actions log that contains paths and sizes, never file contents or secrets.
/// </summary>
public sealed class WorkspaceTools : IToolRunner
{
    private const int MaxReadChars = 200_000;
    private const int MaxWriteChars = 400_000;
    private const int MaxListEntries = 200;
    private static readonly string[] SkipDirectories = { "bin", "obj", ".git", "node_modules", ".vs" };

    private readonly Workspace _workspace;
    private readonly string _logPath;
    private readonly object _logGate = new();

    public WorkspaceTools(Workspace workspace, string logPath)
    {
        _workspace = workspace;
        _logPath = logPath;
    }

    public bool AllowShell { get; set; }

    /// <summary>Optional shell commands run before/after every tool call.</summary>
    public string PreHook { get; set; } = "";
    public string PostHook { get; set; } = "";

    /// <summary>When set, every fs.write records the previous bytes and a diff.</summary>
    public CheckpointStore? Checkpoints { get; set; }
    public string RunId { get; set; } = "";
    public string TaskId { get; set; } = "";

    public IReadOnlyList<string> Names { get; } = new[] { "fs.list", "fs.read", "fs.write", "shell.run" };

    public async Task<ToolOutcome> RunAsync(string tool, JsonObject args, CancellationToken ct)
    {
        ToolOutcome outcome;
        if (!string.IsNullOrWhiteSpace(PreHook))
        {
            var hook = await RunHookAsync(PreHook, tool, args, true, ct);
            if (!hook.Ok)
            {
                outcome = new ToolOutcome(false, "pre_hook_failed: " + hook.Text);
                Log(tool, args, outcome);
                return outcome;
            }
        }
        try
        {
            outcome = tool switch
            {
                "fs.list" => List(args),
                "fs.read" => Read(args),
                "fs.write" => Write(args),
                "shell.run" => await ShellAsync(args, ct),
                _ => new ToolOutcome(false, "unknown_tool: " + tool)
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            outcome = new ToolOutcome(false, "tool_error: " + ex.GetType().Name + ": " + ex.Message);
        }

        if (!string.IsNullOrWhiteSpace(PostHook))
        {
            var hook = await RunHookAsync(PostHook, tool, args, outcome.Ok, ct);
            if (!hook.Ok)
                outcome = outcome with { Text = outcome.Text + "\npost_hook_failed: " + hook.Text };
        }

        Log(tool, args, outcome);
        return outcome;
    }

    private async Task<(bool Ok, string Text)> RunHookAsync(
        string command, string tool, JsonObject args, bool ok, CancellationToken ct)
    {
        var arguments = args.ToJsonString();
        if (arguments.Length > 2000) arguments = arguments[..2000] + "…";
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MINUAI_TOOL"] = tool,
            ["MINUAI_TOOL_OK"] = ok ? "1" : "0",
            ["MINUAI_TOOL_ARGS"] = arguments,
            ["MINUAI_WORKSPACE"] = _workspace.Root
        };
        return await ShellRunner.RunAsync(_workspace.Root, command, ct, 30, environment);
    }

    private ToolOutcome List(JsonObject args)
    {
        var relative = args.Str("path", ".");
        if (!_workspace.TryResolve(relative, out var full, out var error))
            return new ToolOutcome(false, error);
        if (!Directory.Exists(full)) return new ToolOutcome(false, "not_a_directory");

        var depth = Math.Clamp(args.Int("depth", 3), 1, 6);
        var results = new List<string>();
        Walk(full, 0, depth, results);
        return new ToolOutcome(true, results.Count == 0
            ? "(empty)"
            : string.Join('\n', results));
    }

    private void Walk(string directory, int level, int depth, List<string> results)
    {
        if (level >= depth || results.Count >= MaxListEntries) return;
        IEnumerable<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(directory); }
        catch { return; }

        foreach (var entry in entries.OrderBy(e => e, StringComparer.OrdinalIgnoreCase))
        {
            if (results.Count >= MaxListEntries) return;
            var name = Path.GetFileName(entry);
            if (SkipDirectories.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (Directory.Exists(entry))
            {
                results.Add(_workspace.Relative(entry) + "/");
                Walk(entry, level + 1, depth, results);
            }
            else
            {
                results.Add(_workspace.Relative(entry));
            }
        }
    }

    private ToolOutcome Read(JsonObject args)
    {
        if (!_workspace.TryResolve(args.Str("path"), out var full, out var error))
            return new ToolOutcome(false, error);
        if (!File.Exists(full)) return new ToolOutcome(false, "file_not_found");

        var info = new FileInfo(full);
        if (info.Length > MaxReadChars * 4) return new ToolOutcome(false, "file_too_large");

        var text = File.ReadAllText(full, Encoding.UTF8);
        if (text.Contains('\0')) return new ToolOutcome(false, "binary_file");
        if (text.Length > MaxReadChars) text = text[..MaxReadChars] + "\n…(truncated)";
        return new ToolOutcome(true, text);
    }

    private ToolOutcome Write(JsonObject args)
    {
        if (!_workspace.TryResolve(args.Str("path"), out var full, out var error))
            return new ToolOutcome(false, error);

        var content = args.Str("content");
        if (content.Length > MaxWriteChars) return new ToolOutcome(false, "content_too_large");

        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        byte[]? previous = null;
        try { if (File.Exists(full)) previous = File.ReadAllBytes(full); }
        catch { previous = null; }

        File.WriteAllText(full, content, new UTF8Encoding(false));
        var relative = _workspace.Relative(full);
        var entry = Checkpoints?.Record(RunId, TaskId, _workspace.Root, full, relative,
            previous, content);
        return new ToolOutcome(true, $"wrote {relative} ({content.Length} chars)",
            ChangeId: entry?.Id, Path: relative);
    }

    private async Task<ToolOutcome> ShellAsync(JsonObject args, CancellationToken ct)
    {
        if (!AllowShell) return new ToolOutcome(false, "shell_not_allowed");
        var command = args.Str("command").Trim();
        if (command.Length == 0) return new ToolOutcome(false, "empty_command");
        var result = await ShellRunner.RunAsync(_workspace.Root, command, ct);
        return new ToolOutcome(result.Ok, result.Text);
    }

    private void Log(string tool, JsonObject args, ToolOutcome outcome)
    {
        var detail = tool switch
        {
            "fs.write" => args.Str("path") + " (" + args.Str("content").Length + " chars)",
            "fs.read" => args.Str("path"),
            "fs.list" => args.Str("path", "."),
            "shell.run" => args.Str("command"),
            _ => ""
        };
        if (detail.Length > 200) detail = detail[..200] + "…";

        var line = $"{DateTimeOffset.UtcNow:O}\t{tool}\tok={outcome.Ok}\t{detail}";
        lock (_logGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
                File.AppendAllText(_logPath, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch
            {
                // logging must never break the run
            }
        }
    }
}
