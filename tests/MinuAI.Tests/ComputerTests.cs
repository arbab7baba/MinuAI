using System.Text.Json.Nodes;
using MinuAI.Agent;
using MinuAI.Computer;
using MinuAI.Core.Gateway;

namespace MinuAI.Tests;

public sealed class ComputerTests : IDisposable
{
    private readonly string _root;

    public ComputerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "minuai-computer-" + Guid.NewGuid().ToString("n")[..8]);
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void KeyChordsBecomeVirtualKeys()
    {
        Assert.Equal(new ushort[] { 0x11, 0x10, 0x41 }, KeyChord.Parse("ctrl+shift+a"));
        Assert.Equal(new ushort[] { 0x0D }, KeyChord.Parse("Enter"));
        Assert.Empty(KeyChord.Parse("ctrl+notakey"));
        Assert.Empty(KeyChord.Parse(""));
    }

    [Fact]
    public void PolicyOnlyAsksForActionsThatTouchTheDesktop()
    {
        Assert.Equal(ActionRisk.ReadOnly, ComputerPolicy.Classify("screen.capture"));
        Assert.Equal(ActionRisk.Input, ComputerPolicy.Classify("mouse.click"));
        Assert.Equal(ActionRisk.Unknown, ComputerPolicy.Classify("fs.delete"));

        Assert.False(ComputerPolicy.NeedsConfirmation(false, ActionRisk.ReadOnly));
        Assert.True(ComputerPolicy.NeedsConfirmation(false, ActionRisk.Input));
        Assert.False(ComputerPolicy.NeedsConfirmation(true, ActionRisk.Input));
        Assert.True(ComputerPolicy.NeedsConfirmation(true, ActionRisk.Dangerous));
    }

    [Fact]
    public void TheRealScreenshotIsAPng()
    {
        var png = new WindowsHost().Screenshot();
        Assert.True(png.Length > 1000);
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);
        Assert.Equal((byte)'N', png[2]);
        Assert.Equal((byte)'G', png[3]);
    }

    [Fact]
    public void TheRealWindowListReturnsTitledWindows()
    {
        var windows = new WindowsHost().Windows();
        Assert.All(windows, window => Assert.False(string.IsNullOrWhiteSpace(window.Title)));
    }

    [Fact]
    public async Task ManualModeAsksBeforeClicking()
    {
        var host = new FakeHost();
        var session = new ComputerSession();
        session.ConfirmationRequested += request => session.Resolve(request.ActionId, approve: false);
        var tools = new ComputerTools(host, session, Path.Combine(_root, "actions.log"), autoMode: false);

        var outcome = await tools.RunAsync("mouse.click",
            new JsonObject { ["x"] = 10, ["y"] = 20 }, default);

        Assert.False(outcome.Ok);
        Assert.Equal("denied_by_user", outcome.Text);
        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task ApprovedActionsReallyRun()
    {
        var host = new FakeHost();
        var session = new ComputerSession();
        session.ConfirmationRequested += request => session.Resolve(request.ActionId, approve: true);
        var tools = new ComputerTools(host, session, Path.Combine(_root, "actions.log"), autoMode: false);

        var outcome = await tools.RunAsync("mouse.click",
            new JsonObject { ["x"] = 10, ["y"] = 20, ["button"] = "left" }, default);

        Assert.True(outcome.Ok);
        Assert.Contains("click left 10,20 x1", host.Calls);
    }

    [Fact]
    public async Task AutoModeSkipsThePromptForInput()
    {
        var host = new FakeHost();
        var session = new ComputerSession();
        var asked = false;
        session.ConfirmationRequested += _ => asked = true;
        var tools = new ComputerTools(host, session, Path.Combine(_root, "actions.log"), autoMode: true);

        var outcome = await tools.RunAsync("keyboard.type",
            new JsonObject { ["text"] = "hello" }, default);

        Assert.True(outcome.Ok);
        Assert.False(asked);
        Assert.Contains("type 5", host.Calls);
    }

    [Fact]
    public async Task TheKillSwitchRejectsEveryFurtherAction()
    {
        var host = new FakeHost();
        var session = new ComputerSession();
        session.Kill();
        var tools = new ComputerTools(host, session, Path.Combine(_root, "actions.log"), autoMode: true);

        var outcome = await tools.RunAsync("mouse.click",
            new JsonObject { ["x"] = 1, ["y"] = 1 }, default);

        Assert.False(outcome.Ok);
        Assert.Equal("killed", outcome.Text);
        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task TheActionLogNeverContainsTypedText()
    {
        var host = new FakeHost();
        var session = new ComputerSession();
        var log = Path.Combine(_root, "actions.log");
        var tools = new ComputerTools(host, session, log, autoMode: true);

        await tools.RunAsync("keyboard.type", new JsonObject { ["text"] = "secret123" }, default);

        var text = File.ReadAllText(log);
        Assert.Contains("keyboard.type", text);
        Assert.Contains("9 characters", text);
        Assert.DoesNotContain("secret123", text);
    }

    [Fact]
    public async Task TheLoopAttachesTheScreenshotAsAnImageMessage()
    {
        var seen = new List<JsonArray>();
        var calls = 0;
        var model = new FakeModel(messages =>
        {
            seen.Add((JsonArray)messages.DeepClone());
            calls++;
            return calls == 1
                ? """{"tool":"screen.capture","args":{}}"""
                : """{"final":true,"summary":"looked at the screen"}""";
        });
        var tools = new ImageTool();
        var loop = new AgentLoop(model, tools);

        var outcome = await loop.RunAsync("m", "computer", "look", default);

        Assert.True(outcome.Ok);
        var last = seen[1][seen[1].Count - 1]!;
        var content = last["content"] as JsonArray;
        Assert.NotNull(content);
        Assert.Equal("image_url", content![1]!["type"]!.GetValue<string>());
        Assert.StartsWith("data:image/png;base64,",
            content[1]!["image_url"]!["url"]!.GetValue<string>());
    }

    [Fact]
    public async Task ServiceRunsAGoalAndWritesAReport()
    {
        var calls = 0;
        var model = new FakeModel(_ =>
        {
            calls++;
            return calls == 1
                ? """{"tool":"window.list","args":{}}"""
                : """{"final":true,"summary":"listed the windows"}""";
        });
        using var store = new ComputerStore(_root);
        var service = new ComputerService(model, store, new FakeHost(),
            Path.Combine(_root, "actions.log"));
        var run = service.Create(new ComputerRequest("list windows", "m", "auto", "en", false));

        await service.StartAsync(run.Id);

        var finished = store.Run(run.Id)!;
        Assert.Equal("done", finished.Status);
        Assert.Equal("listed the windows", finished.Report);
        Assert.Contains(store.Events(run.Id, 0), e => e.Type == "step");
        Assert.Contains(store.Events(run.Id, 0), e => e.Status == "done");
    }

    private sealed class ImageTool : IToolRunner
    {
        public IReadOnlyList<string> Names { get; } = new[] { "screen.capture" };

        public Task<ToolOutcome> RunAsync(string tool, JsonObject args, CancellationToken ct) =>
            Task.FromResult(new ToolOutcome(true, "screenshot attached",
                "data:image/png;base64,AAAA"));
    }

    private sealed class FakeHost : IComputerHost
    {
        public List<string> Calls { get; } = new();

        public byte[] Screenshot()
        {
            Calls.Add("screenshot");
            return new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        }

        public void Move(int x, int y) => Calls.Add($"move {x},{y}");
        public void Click(int x, int y, string button, int count) =>
            Calls.Add($"click {button} {x},{y} x{count}");
        public void Scroll(int x, int y, int delta) => Calls.Add($"scroll {delta}");
        public void Type(string text) => Calls.Add("type " + text.Length);
        public void Key(string chord) => Calls.Add("key " + chord);
        public IReadOnlyList<WindowInfo> Windows() =>
            new[] { new WindowInfo("Fake", 1, 0, 0, 100, 100) };
        public bool Focus(string titlePart) => true;
        public string ForegroundTitle() => "Fake";
    }

    private sealed class FakeModel : IChatModel
    {
        private readonly Func<JsonArray, string> _handler;

        public FakeModel(Func<JsonArray, string> handler) => _handler = handler;

        public Task<LlmReply> CompleteAsync(string model, JsonArray messages, CancellationToken ct) =>
            Task.FromResult(new LlmReply(true, _handler(messages)));
    }
}
