using System.Diagnostics;
using System.Text.Json.Nodes;
using MinuAI.Agent;
using MinuAI.Tools.Goals;

namespace MinuAI.Tools.Agents;

/// <summary>Wraps a model and counts characters so a budget can be enforced.</summary>
public sealed class CountingChatModel : IChatModel
{
    private readonly IChatModel _inner;
    private long _chars;

    public CountingChatModel(IChatModel inner) => _inner = inner;

    public long ApproxTokens => Interlocked.Read(ref _chars) / 4;

    public async Task<LlmReply> CompleteAsync(string model, JsonArray messages, CancellationToken ct)
    {
        var promptChars = messages.Sum(message => message?.ToJsonString().Length ?? 0);
        var reply = await _inner.CompleteAsync(model, messages, ct);
        Interlocked.Add(ref _chars, promptChars + reply.Text.Length);
        return reply;
    }
}

/// <summary>Exposes only the read tools, so plan mode cannot change anything.</summary>
public sealed class ReadOnlyTools : IToolRunner
{
    private readonly IToolRunner _inner;

    public ReadOnlyTools(IToolRunner inner) => _inner = inner;

    public IReadOnlyList<string> Names { get; } = new[] { "fs.list", "fs.read" };

    public Task<ToolOutcome> RunAsync(string tool, JsonObject args, CancellationToken ct) =>
        tool is "fs.list" or "fs.read"
            ? _inner.RunAsync(tool, args, ct)
            : Task.FromResult(new ToolOutcome(false, "read_only_mode: " + tool + " is not allowed"));
}

/// <summary>Plan mode: read the workspace, write nothing, return a numbered plan.</summary>
public sealed class PlanService
{
    private readonly IChatModel _model;

    public PlanService(IChatModel model) => _model = model;

    public async Task<AgentOutcome> PlanAsync(string model, string workspaceRoot,
        IToolRunner tools, string goal, CancellationToken ct)
    {
        var system = """
            You are MinuAI in PLAN MODE. You may call only fs.list and fs.read.
            You must not write files, run shell commands, or change anything.
            Explore the workspace enough to understand the task, then reply with a
            plain-text plan: goal, numbered steps, files to touch, risks, and how to
            verify the result. Do not emit a tool call in your final answer.
            """;
        var task = $"Workspace: {workspaceRoot}\nGoal: {goal}";
        var loop = new AgentLoop(_model, new ReadOnlyTools(tools)) { MaxSteps = 6 };
        return await loop.RunAsync(model, system, task, ct);
    }
}

public sealed record SubagentRequest(string Name, string Task, string Model);

public sealed record SubagentResult(
    string Name,
    bool Ok,
    string Summary,
    string Error,
    int Steps,
    long Ms);

/// <summary>Runs several independent agent loops in parallel with a hard cap.</summary>
public sealed class SubagentRunner
{
    private readonly IChatModel _model;
    private readonly Func<string, IToolRunner> _toolsFor;
    private readonly int _maxParallel;

    public SubagentRunner(IChatModel model, Func<string, IToolRunner> toolsFor, int maxParallel = 3)
    {
        _model = model;
        _toolsFor = toolsFor;
        _maxParallel = Math.Clamp(maxParallel, 1, 8);
    }

    public async Task<List<SubagentResult>> RunAsync(string systemPrompt,
        IReadOnlyList<SubagentRequest> requests, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(_maxParallel, _maxParallel);
        var tasks = requests.Select(async request =>
        {
            await gate.WaitAsync(ct);
            var started = Stopwatch.StartNew();
            try
            {
                var loop = new AgentLoop(_model, _toolsFor(request.Name)) { MaxSteps = 6 };
                var outcome = await loop.RunAsync(request.Model, systemPrompt, request.Task, ct);
                return new SubagentResult(request.Name, outcome.Ok, outcome.Summary,
                    outcome.Error, outcome.Steps.Count, started.ElapsedMilliseconds);
            }
            catch (OperationCanceledException)
            {
                return new SubagentResult(request.Name, false, "", "cancelled",
                    0, started.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                return new SubagentResult(request.Name, false, "",
                    ex.GetType().Name + ": " + ex.Message, 0, started.ElapsedMilliseconds);
            }
            finally
            {
                gate.Release();
            }
        }).ToList();
        return (await Task.WhenAll(tasks)).ToList();
    }
}

/// <summary>Runs one agent task under a token and time budget and records the outcome.</summary>
public sealed class GoalService
{
    private readonly GoalStore _store;

    public GoalService(GoalStore store) => _store = store;

    public async Task<Goal> RunAsync(Goal goal, IChatModel model, IToolRunner tools,
        string systemPrompt, CancellationToken outer)
    {
        var counting = new CountingChatModel(model);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(outer);
        budget.CancelAfter(TimeSpan.FromSeconds(goal.BudgetSeconds));
        var started = Stopwatch.StartNew();
        _store.Update(goal.Id, g => g.Status = "active");

        var loop = new AgentLoop(counting, tools) { MaxSteps = 10 };
        try
        {
            var outcome = await loop.RunAsync(goal.Model, systemPrompt, goal.Prompt, budget.Token);
            var elapsed = started.Elapsed.TotalSeconds;
            var used = counting.ApproxTokens;
            var overBudget = used > goal.BudgetTokens;
            _store.Update(goal.Id, g =>
            {
                g.UsedTokens = used;
                g.ElapsedSeconds = Math.Round(elapsed, 1);
                g.Status = outcome.Ok && !overBudget ? "complete" : "failed";
                g.Result = outcome.Summary;
                g.Error = overBudget ? "token_budget_exceeded" : outcome.Error;
            });
        }
        catch (OperationCanceledException)
        {
            _store.Update(goal.Id, g =>
            {
                g.UsedTokens = counting.ApproxTokens;
                g.ElapsedSeconds = Math.Round(started.Elapsed.TotalSeconds, 1);
                g.Status = outer.IsCancellationRequested ? "stopped" : "failed";
                g.Error = outer.IsCancellationRequested ? "cancelled" : "time_budget_exceeded";
            });
        }
        return _store.Get(goal.Id)!;
    }
}
