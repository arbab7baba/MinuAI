using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Core.Gateway;

namespace MinuAI.Agent;

/// <summary>
/// Plans a goal into tasks, runs them in parallel with a real tool loop,
/// reviews each result, and writes a final report. One kill switch per run.
/// </summary>
public sealed class CoworkService
{
    private const int MaxTasks = 6;

    private readonly IChatModel _model;
    private readonly CoworkStore _store;
    private readonly CheckpointStore _checkpoints;
    private readonly string _logPath;
    private readonly Func<(string Pre, string Post)>? _hooks;
    private readonly Func<CancellationToken, Task<IToolRunner?>>? _extraTools;
    private readonly Dictionary<string, CancellationTokenSource> _running = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public CoworkService(IChatModel model, CoworkStore store, string logPath,
        CheckpointStore? checkpoints = null, Func<(string Pre, string Post)>? hooks = null,
        Func<CancellationToken, Task<IToolRunner?>>? extraTools = null)
    {
        _model = model;
        _store = store;
        _logPath = logPath;
        _checkpoints = checkpoints ?? new CheckpointStore(Path.GetTempPath());
        _hooks = hooks;
        _extraTools = extraTools;
    }

    public CoworkRun Create(CoworkRequest request) => _store.Create(request);

    public bool IsRunning(string runId)
    {
        lock (_gate) return _running.ContainsKey(runId);
    }

    /// <summary>Cancels the run. Returns false when it is not running.</summary>
    public bool Kill(string runId)
    {
        lock (_gate)
        {
            if (!_running.TryGetValue(runId, out var cts)) return false;
            cts.Cancel();
            return true;
        }
    }

    public async Task StartAsync(string runId)
    {
        var run = _store.Run(runId);
        if (run is null) return;

        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            if (_running.ContainsKey(runId)) return;
            _running[runId] = cts;
        }

        try
        {
            await ExecuteAsync(run, cts.Token);
        }
        catch (OperationCanceledException)
        {
            _store.Finish(runId, "killed", Report(run, _store.Tasks(runId), "killed"));
            Emit(runId, "run", "", "killed", "killed");
        }
        catch (Exception ex)
        {
            foreach (var task in _store.Tasks(runId).Where(t => t.Status is "queued" or "running"))
                _store.UpdateTask(task.Id, status: "failed", output: ex.Message);
            _store.Finish(runId, "failed", ex.GetType().Name + ": " + ex.Message);
            Emit(runId, "run", "", ex.Message, "failed");
        }
        finally
        {
            lock (_gate) _running.Remove(runId);
            cts.Dispose();
        }
    }

    private async Task ExecuteAsync(CoworkRun run, CancellationToken ct)
    {
        _store.SetStatus(run.Id, "planning");
        Emit(run.Id, "run", "", "planning", "planning");

        var planned = await PlanAsync(run, ct);
        var tasks = new List<CoworkTask>();
        for (var index = 0; index < planned.Count; index++)
        {
            var item = planned[index];
            tasks.Add(_store.AddTask(run.Id, index, item.Title, item.Input, item.Acceptance));
        }
        Emit(run.Id, "run", "", "tasks=" + tasks.Count, "running");
        _store.SetStatus(run.Id, "running");

        using var semaphore = new SemaphoreSlim(run.MaxParallel, run.MaxParallel);
        await Task.WhenAll(tasks.Select(task => RunTaskAsync(run, task, semaphore, ct)));

        ct.ThrowIfCancellationRequested();
        var report = Report(run, _store.Tasks(run.Id), "done");
        _store.Finish(run.Id, "done", report);
        Emit(run.Id, "run", "", report, "done");
    }

    private async Task RunTaskAsync(
        CoworkRun run, CoworkTask task, SemaphoreSlim semaphore, CancellationToken ct)
    {
        await semaphore.WaitAsync(ct);
        try
        {
            _store.UpdateTask(task.Id, status: "running");
            Emit(run.Id, "task", task.Id, task.Title, "running");

            if (!Workspace.TryOpen(run.Workspace, out var workspace, out var error))
            {
                _store.UpdateTask(task.Id, status: "failed", output: error);
                Emit(run.Id, "task", task.Id, error, "failed");
                return;
            }

            var hooks = _hooks?.Invoke() ?? (Pre: "", Post: "");
            var tools = new WorkspaceTools(workspace, _logPath)
            {
                AllowShell = run.AllowShell,
                Checkpoints = _checkpoints,
                PreHook = hooks.Pre,
                PostHook = hooks.Post,
                RunId = run.Id,
                TaskId = task.Id
            };
            IToolRunner runner = tools;
            if (_extraTools is not null && await _extraTools(ct) is { } extra)
                runner = new CompositeTools(tools, extra);
            var loop = new AgentLoop(_model, runner);
            var outcome = await loop.RunAsync(run.Model, WorkerPrompt(run.Language, tools.Names),
                TaskPrompt(task), ct);

            var output = outcome.Ok
                ? outcome.Summary
                : "error: " + outcome.Error;
            var files = string.Join('\n', outcome.Steps
                .Where(step => step.Tool == "fs.write" && step.Ok)
                .Select(step => WrittenPath(step.Args))
                .Where(path => path.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase));
            _store.UpdateTask(task.Id, output: output, steps: outcome.Steps.Count, files: files);

            if (!outcome.Ok)
            {
                _store.UpdateTask(task.Id, status: "failed");
                Emit(run.Id, "task", task.Id, outcome.Error, "failed");
                return;
            }

            var review = await ReviewAsync(run, task, output, ct);
            _store.UpdateTask(task.Id, status: "done", review: review.Notes,
                reviewPass: review.Pass);
            Emit(run.Id, "task", task.Id,
                review.Pass ? "passed" : "needs review: " + review.Notes,
                review.Pass ? "done" : "review_failed");
        }
        catch (OperationCanceledException)
        {
            _store.UpdateTask(task.Id, status: "killed");
            Emit(run.Id, "task", task.Id, "killed", "killed");
            throw;
        }
        finally
        {
            semaphore.Release();
        }
    }

    private async Task<List<PlannedTask>> PlanAsync(CoworkRun run, CancellationToken ct)
    {
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = PlannerPrompt(run.Language) },
            new JsonObject { ["role"] = "user", ["content"] = run.Goal }
        };
        var reply = await _model.CompleteAsync(run.Model, messages, ct);
        var plan = reply.Ok ? JsonProtocol.FindObject(reply.Text) : null;
        var list = plan?["tasks"] as JsonArray;

        var planned = new List<PlannedTask>();
        if (list is not null)
        {
            foreach (var node in list.Take(MaxTasks))
            {
                if (node is not JsonObject item) continue;
                var title = item.Str("title").Trim();
                if (title.Length == 0) continue;
                planned.Add(new PlannedTask(
                    title,
                    item.Str("input", run.Goal),
                    item.Str("acceptance")));
            }
        }

        if (planned.Count == 0)
            planned.Add(new PlannedTask(run.Title, run.Goal, ""));
        return planned;
    }

    private async Task<ReviewResult> ReviewAsync(
        CoworkRun run, CoworkTask task, string output, CancellationToken ct)
    {
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = ReviewerPrompt(run.Language) },
            new JsonObject
            {
                ["role"] = "user",
                ["content"] = "TASK: " + task.Title + "\nACCEPTANCE: " + task.Acceptance +
                              "\nWORKER OUTPUT:\n" + output
            }
        };
        var reply = await _model.CompleteAsync(run.Model, messages, ct);
        var verdict = reply.Ok ? JsonProtocol.FindObject(reply.Text) : null;
        if (verdict is null)
            return new ReviewResult(false, reply.Ok ? "unparsed review" : reply.ErrorCode);
        return new ReviewResult(verdict.Bool("pass"), verdict.Str("notes"));
    }

    private string Report(CoworkRun run, List<CoworkTask> tasks, string status)
    {
        var english = run.Language == "en";
        var done = tasks.Count(t => t.Status == "done");
        var failed = tasks.Count(t => t.Status is "failed" or "killed");
        var passed = tasks.Count(t => t.ReviewPass);
        var files = tasks
            .SelectMany(t => t.Files.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var builder = new StringBuilder();
        builder.AppendLine(english ? $"Final report — {run.Title}" : $"گزارش نهایی — {run.Title}");
        builder.AppendLine((english ? "Goal: " : "هدف: ") + run.Goal);
        builder.AppendLine((english ? "Status: " : "وضعیت: ") + status);
        builder.AppendLine(english
            ? $"Tasks: {done}/{tasks.Count} done, {failed} failed, {passed} passed review"
            : $"کارها: {done} از {tasks.Count} انجام شد، {failed} ناموفق، {passed} تأییدشده");

        foreach (var task in tasks)
        {
            var mark = task.Status switch
            {
                "done" => task.ReviewPass ? "✔" : "•",
                "failed" => "✖",
                "killed" => "■",
                _ => "…"
            };
            builder.AppendLine($"{mark} {task.Title} [{task.Status}]" +
                (task.Review.Length > 0 ? " — " + task.Review : ""));
        }

        if (files.Length > 0)
        {
            builder.AppendLine(english ? "Files written:" : "فایل‌های نوشته‌شده:");
            foreach (var file in files) builder.AppendLine("  " + file);
        }
        else
        {
            builder.AppendLine(english ? "No files were written." : "هیچ فایلی نوشته نشد.");
        }
        return builder.ToString().TrimEnd();
    }

    private static string WrittenPath(string args)
    {
        try
        {
            return JsonNode.Parse(args) is JsonObject obj ? obj.Str("path") : "";
        }
        catch
        {
            return "";
        }
    }

    private void Emit(string runId, string type, string taskId, string text, string status)
    {
        var clean = text.Length <= 2000 ? text : text[..2000] + "…";
        _store.AddEvent(runId, type, taskId, clean, status);
    }

    private static string PlannerPrompt(string language) => $$$"""
        You are the planner of MinuAI Cowork.
        Split the user's goal into at most {{{MaxTasks}}} independent, concrete tasks that can run in parallel.
        Reply with ONLY a JSON object, no prose:
        {"tasks":[{"title":"short title","input":"exact instruction for the worker","acceptance":"how to verify it"}]}
        Write every title, input and acceptance criterion in {{{(language == "en" ? "English" : "Persian (Farsi)")}}}.
        """;

    private static string WorkerPrompt(string language, IReadOnlyList<string> tools) => $$$"""
        You are a worker agent in MinuAI Cowork. You may only touch files inside the workspace folder.
        Available tools: {{{string.Join(", ", tools)}}}.
        To call a tool reply with ONLY one JSON object:
        {"tool":"fs.list","args":{"path":".","depth":3}}
        {"tool":"fs.read","args":{"path":"notes.md"}}
        {"tool":"fs.write","args":{"path":"notes.md","content":"..."}}
        {"tool":"shell.run","args":{"command":"dir"}}
        After each call you receive a TOOL_RESULT message. When the task is finished reply with ONLY:
        {"final":true,"summary":"what you did and what you verified","acceptance":"how it meets the criteria"}
        Rules: never invent file contents you did not read; never write outside the workspace;
        keep the summary under 400 words; write the summary in {{{(language == "en" ? "English" : "Persian (Farsi)")}}}.
        """;

    private static string ReviewerPrompt(string language) => $$$"""
        You are the reviewer in MinuAI Cowork.
        Compare the worker output with the task and its acceptance criteria.
        Reply with ONLY: {"pass":true,"notes":"short reason"} or {"pass":false,"notes":"what is missing"}.
        Write the notes in {{{(language == "en" ? "English" : "Persian (Farsi)")}}}.
        """;

    private static string TaskPrompt(CoworkTask task) =>
        "TASK: " + task.Title + "\n\nINSTRUCTION:\n" + task.Input +
        (task.Acceptance.Length > 0 ? "\n\nACCEPTANCE CRITERIA:\n" + task.Acceptance : "");

    private sealed record PlannedTask(string Title, string Input, string Acceptance);
    private sealed record ReviewResult(bool Pass, string Notes);
}
