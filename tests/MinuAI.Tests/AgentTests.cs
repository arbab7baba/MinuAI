using System.Text.Json.Nodes;
using MinuAI.Agent;
using MinuAI.Core.Gateway;

namespace MinuAI.Tests;

public sealed class AgentTests : IDisposable
{
    private readonly string _root;
    private readonly string _workspace;

    public AgentTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "minuai-agent-" + Guid.NewGuid().ToString("n")[..8]);
        _workspace = Path.Combine(_root, "ws");
        Directory.CreateDirectory(_workspace);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void FindsTheToolCallInsideProseAndAFence()
    {
        var text = """
            Sure, I will write the file now.
            ```json
            {"tool":"fs.write","args":{"path":"a.md","content":"hi {not json}"}}
            ```
            """;
        var call = JsonProtocol.FindObject(text);
        Assert.NotNull(call);
        Assert.Equal("fs.write", call!.Str("tool"));
        Assert.Equal("a.md", (call["args"] as JsonObject)!.Str("path"));
    }

    [Fact]
    public void WorkspaceRejectsEscapesAndAbsolutePaths()
    {
        var workspace = new Workspace(_workspace);
        Assert.False(workspace.TryResolve("../outside.txt", out _, out var escape));
        Assert.Equal("outside_workspace", escape);

        Assert.False(workspace.TryResolve(@"C:\Windows\win.ini", out _, out var absolute));
        Assert.Equal("absolute_path", absolute);

        Assert.True(workspace.TryResolve("notes/a.md", out var full, out _));
        Assert.StartsWith(workspace.Root, full, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheSameMessageArrayCanBeSentTwice()
    {
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "user", ["content"] = "hi" }
        };
        var first = RouterChatModel.BuildBody("m", messages);
        var second = RouterChatModel.BuildBody("m", messages);

        Assert.Equal("hi", (first["messages"] as JsonArray)![0]!.Str("content"));
        Assert.Equal("hi", (second["messages"] as JsonArray)![0]!.Str("content"));
        Assert.Equal("hi", messages[0]!.Str("content"));
    }

    [Fact]
    public async Task ToolsWriteReadAndListInsideTheWorkspace()
    {
        var workspace = new Workspace(_workspace);
        var tools = new WorkspaceTools(workspace, Path.Combine(_root, "actions.log"));

        var write = await tools.RunAsync("fs.write",
            new JsonObject { ["path"] = "notes/a.md", ["content"] = "hello" }, default);
        Assert.True(write.Ok);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(_workspace, "notes", "a.md")));

        var read = await tools.RunAsync("fs.read", new JsonObject { ["path"] = "notes/a.md" }, default);
        Assert.True(read.Ok);
        Assert.Equal("hello", read.Text);

        var list = await tools.RunAsync("fs.list", new JsonObject { ["path"] = "." }, default);
        Assert.True(list.Ok);
        Assert.Contains("notes/a.md", list.Text);

        Assert.Contains("fs.write", File.ReadAllText(Path.Combine(_root, "actions.log")));
    }

    [Fact]
    public async Task ShellIsRefusedUnlessTheRunEnabledIt()
    {
        var workspace = new Workspace(_workspace);
        var tools = new WorkspaceTools(workspace, Path.Combine(_root, "actions.log"));
        var outcome = await tools.RunAsync("shell.run",
            new JsonObject { ["command"] = "echo hi" }, default);
        Assert.False(outcome.Ok);
        Assert.Equal("shell_not_allowed", outcome.Text);
    }

    [Fact]
    public async Task LoopRunsTheToolThenAcceptsTheFinalAnswer()
    {
        var calls = 0;
        var model = new FakeModel((messages, _) =>
        {
            calls++;
            return Task.FromResult(calls == 1
                ? """{"tool":"fs.write","args":{"path":"out.md","content":"done"}}"""
                : """{"final":true,"summary":"wrote out.md","acceptance":"file exists"}""");
        });
        var workspace = new Workspace(_workspace);
        var loop = new AgentLoop(model, new WorkspaceTools(workspace, Path.Combine(_root, "a.log")));

        var outcome = await loop.RunAsync("m", "worker", "write out.md", default);

        Assert.True(outcome.Ok);
        Assert.Equal("wrote out.md", outcome.Summary);
        Assert.Single(outcome.Steps);
        Assert.Equal("fs.write", outcome.Steps[0].Tool);
        Assert.True(File.Exists(Path.Combine(_workspace, "out.md")));
    }

    [Fact]
    public async Task LoopStopsAtTheStepBudget()
    {
        var model = new FakeModel((_, _) =>
            Task.FromResult("""{"tool":"fs.list","args":{"path":"."}}"""));
        var workspace = new Workspace(_workspace);
        var loop = new AgentLoop(model, new WorkspaceTools(workspace, Path.Combine(_root, "a.log")))
        {
            MaxSteps = 3
        };

        var outcome = await loop.RunAsync("m", "worker", "loop forever", default);

        Assert.False(outcome.Ok);
        Assert.Equal("max_steps", outcome.Error);
        Assert.Equal(3, outcome.Steps.Count);
    }

    [Fact]
    public async Task CoworkPlansRunsAndWritesAReport()
    {
        var counter = 0;
        var model = new FakeModel((messages, _) =>
        {
            var system = messages[0]!.Str("content");
            if (system.Contains("planner", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult("""
                    {"tasks":[
                      {"title":"First","input":"write first.txt","acceptance":"file exists"},
                      {"title":"Second","input":"write second.txt","acceptance":"file exists"}
                    ]}
                    """);
            if (system.Contains("reviewer", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult("""{"pass":true,"notes":"ok"}""");

            var last = messages[messages.Count - 1]!.Str("content");
            if (last.StartsWith("TOOL_RESULT", StringComparison.Ordinal))
                return Task.FromResult("""{"final":true,"summary":"wrote the file","acceptance":"exists"}""");
            var name = "file" + Interlocked.Increment(ref counter) + ".txt";
            return Task.FromResult(
                $$$"""{"tool":"fs.write","args":{"path":"{{{name}}}","content":"x"}}""");
        });

        using var store = new CoworkStore(_root);
        var service = new CoworkService(model, store, Path.Combine(_root, "actions.log"));
        var run = service.Create(new CoworkRequest("Plan", "write two files", _workspace, "m", 2, false, "en"));

        await service.StartAsync(run.Id);

        var finished = store.Run(run.Id)!;
        Assert.Equal("done", finished.Status);
        var tasks = store.Tasks(run.Id);
        Assert.Equal(2, tasks.Count);
        Assert.All(tasks, task => Assert.Equal("done", task.Status));
        Assert.All(tasks, task => Assert.True(task.ReviewPass));
        Assert.Contains("First", finished.Report);
        Assert.Contains("file1.txt", finished.Report);
        Assert.Contains("file2.txt", finished.Report);
        Assert.NotEmpty(store.Events(run.Id, 0));
    }

    [Fact]
    public async Task CoworkKillSwitchStopsTheRun()
    {
        var model = new FakeModel(async (messages, ct) =>
        {
            var system = messages[0]!.Str("content");
            if (system.Contains("planner", StringComparison.OrdinalIgnoreCase))
                return """{"tasks":[{"title":"Slow","input":"wait","acceptance":"none"}]}""";
            await Task.Delay(Timeout.Infinite, ct);
            return """{"final":true,"summary":"never","acceptance":"never"}""";
        });

        using var store = new CoworkStore(_root);
        var service = new CoworkService(model, store, Path.Combine(_root, "actions.log"));
        var run = service.Create(new CoworkRequest("Kill", "wait forever", _workspace, "m", 1, false, "en"));

        var work = service.StartAsync(run.Id);
        for (var i = 0; i < 100 && !service.IsRunning(run.Id); i++) await Task.Delay(20);
        for (var i = 0; i < 100 && store.Tasks(run.Id).All(t => t.Status != "running"); i++)
            await Task.Delay(20);

        Assert.True(service.Kill(run.Id));
        await work.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("killed", store.Run(run.Id)!.Status);
        Assert.False(service.IsRunning(run.Id));
    }

    [Fact]
    public async Task CoworkNeverRunsMoreTasksThanTheLimit()
    {
        var model = new FakeModel(async (messages, ct) =>
        {
            var system = messages[0]!.Str("content");
            if (system.Contains("planner", StringComparison.OrdinalIgnoreCase))
                return """
                    {"tasks":[
                      {"title":"A","input":"a","acceptance":"a"},
                      {"title":"B","input":"b","acceptance":"b"},
                      {"title":"C","input":"c","acceptance":"c"},
                      {"title":"D","input":"d","acceptance":"d"}
                    ]}
                    """;
            if (system.Contains("reviewer", StringComparison.OrdinalIgnoreCase))
                return """{"pass":true,"notes":"ok"}""";
            await Task.Delay(120, ct);
            return """{"final":true,"summary":"done","acceptance":"ok"}""";
        });

        using var store = new CoworkStore(_root);
        var service = new CoworkService(model, store, Path.Combine(_root, "actions.log"));
        var run = service.Create(new CoworkRequest("Parallel", "four tasks", _workspace, "m", 2, false, "en"));

        await service.StartAsync(run.Id);

        Assert.Equal("done", store.Run(run.Id)!.Status);
        Assert.Equal(4, store.Tasks(run.Id).Count);
        Assert.True(model.MaxConcurrency <= 2, "observed concurrency " + model.MaxConcurrency);
    }

    [Fact]
    public async Task PreHookFailureBlocksTheToolCall()
    {
        var workspace = new Workspace(_workspace);
        var tools = new WorkspaceTools(workspace, Path.Combine(_root, "actions.log"))
        {
            PreHook = "exit /b 3"
        };
        var outcome = await tools.RunAsync("fs.write",
            new JsonObject { ["path"] = "blocked.txt", ["content"] = "x" },
            CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.Contains("pre_hook_failed", outcome.Text);
        Assert.False(File.Exists(Path.Combine(_workspace, "blocked.txt")));
    }

    [Fact]
    public async Task PostHookRunsWithTheToolEnvironment()
    {
        var workspace = new Workspace(_workspace);
        var tools = new WorkspaceTools(workspace, Path.Combine(_root, "actions.log"))
        {
            PostHook = "echo %MINUAI_TOOL% %MINUAI_TOOL_OK% > hook.txt"
        };
        var outcome = await tools.RunAsync("fs.write",
            new JsonObject { ["path"] = "written.txt", ["content"] = "x" },
            CancellationToken.None);

        Assert.True(outcome.Ok);
        var hook = File.ReadAllText(Path.Combine(_workspace, "hook.txt")).Trim();
        Assert.Equal("fs.write 1", hook);
    }

    private sealed class FakeModel : IChatModel
    {
        private readonly Func<JsonArray, CancellationToken, Task<string>> _handler;
        private readonly object _gate = new();
        private int _current;

        public FakeModel(Func<JsonArray, CancellationToken, Task<string>> handler) => _handler = handler;

        public int MaxConcurrency { get; private set; }

        public async Task<LlmReply> CompleteAsync(string model, JsonArray messages, CancellationToken ct)
        {
            lock (_gate)
            {
                _current++;
                MaxConcurrency = Math.Max(MaxConcurrency, _current);
            }
            try
            {
                return new LlmReply(true, await _handler(messages, ct));
            }
            finally
            {
                lock (_gate) _current--;
            }
        }
    }
}
