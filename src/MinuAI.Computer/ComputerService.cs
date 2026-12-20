using System.Text.Json;
using MinuAI.Agent;

namespace MinuAI.Computer;

/// <summary>
/// Runs one Computer Use goal: the model looks at the screen, asks for clicks and
/// keystrokes, and every input action waits for the user unless auto mode is on.
/// </summary>
public sealed class ComputerService
{
    private readonly IChatModel _model;
    private readonly ComputerStore _store;
    private readonly IComputerHost _host;
    private readonly string _logPath;
    private readonly Dictionary<string, (ComputerSession Session, CancellationTokenSource Cts)> _running =
        new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ComputerService(IChatModel model, ComputerStore store, IComputerHost host, string logPath)
    {
        _model = model;
        _store = store;
        _host = host;
        _logPath = logPath;
    }

    public ComputerRun Create(ComputerRequest request) => _store.Create(request);

    public bool IsRunning(string runId)
    {
        lock (_gate) return _running.ContainsKey(runId);
    }

    public bool Kill(string runId)
    {
        lock (_gate)
        {
            if (!_running.TryGetValue(runId, out var entry)) return false;
            entry.Session.Kill();
            entry.Cts.Cancel();
            return true;
        }
    }

    public bool Confirm(string runId, string actionId, bool approve)
    {
        lock (_gate)
            return _running.TryGetValue(runId, out var entry) && entry.Session.Resolve(actionId, approve);
    }

    public async Task StartAsync(string runId)
    {
        var run = _store.Run(runId);
        if (run is null) return;

        var session = new ComputerSession { VisionEnabled = run.Vision };
        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            if (_running.ContainsKey(runId)) return;
            _running[runId] = (session, cts);
        }

        session.ConfirmationRequested += request =>
            _store.AddEvent(runId, "confirm",
                JsonSerializer.Serialize(request, JsonOptions), "waiting");

        try
        {
            _store.SetStatus(runId, "running");
            Emit(runId, "run", "started", "running");

            var tools = new ComputerTools(_host, session, _logPath, run.Mode == "auto");
            var loop = new AgentLoop(_model, tools)
            {
                MaxSteps = 12,
                StepCompleted = step => Emit(runId, "step",
                    step.Tool + " ok=" + step.Ok + " → " + Shorten(step.Result), step.Ok ? "ok" : "error")
            };

            var outcome = await loop.RunAsync(run.Model, Prompt(run.Language, tools.Names),
                run.Goal, cts.Token);

            if (session.Killed)
            {
                _store.Finish(runId, "killed", outcome.Summary);
                Emit(runId, "run", "killed", "killed");
                return;
            }

            var report = outcome.Ok ? outcome.Summary : "error: " + outcome.Error;
            _store.Finish(runId, outcome.Ok ? "done" : "failed", report);
            Emit(runId, "run", Shorten(report), outcome.Ok ? "done" : "failed");
        }
        catch (OperationCanceledException)
        {
            _store.Finish(runId, "killed", "stopped by the user");
            Emit(runId, "run", "killed", "killed");
        }
        catch (Exception ex)
        {
            _store.Finish(runId, "failed", ex.GetType().Name + ": " + ex.Message);
            Emit(runId, "run", ex.Message, "failed");
        }
        finally
        {
            lock (_gate) _running.Remove(runId);
            cts.Dispose();
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private void Emit(string runId, string type, string text, string status) =>
        _store.AddEvent(runId, type, Shorten(text), status);

    private static string Shorten(string text)
    {
        var clean = (text ?? "").Replace('\r', ' ').Trim();
        return clean.Length <= 600 ? clean : clean[..600] + "…";
    }

    private static string Prompt(string language, IReadOnlyList<string> tools) => $$$"""
        You are MinuAI Computer Use. You operate the real Windows desktop through tools.
        Available tools: {{{string.Join(", ", tools)}}}.
        Call a tool by replying with ONLY one JSON object:
        {"tool":"screen.capture","args":{}}
        {"tool":"window.list","args":{}}
        {"tool":"window.foreground","args":{}}
        {"tool":"window.focus","args":{"title":"Notepad"}}
        {"tool":"mouse.move","args":{"x":100,"y":200}}
        {"tool":"mouse.click","args":{"x":100,"y":200,"button":"left","count":1}}
        {"tool":"mouse.scroll","args":{"x":100,"y":200,"delta":-120}}
        {"tool":"keyboard.type","args":{"text":"hello"}}
        {"tool":"keyboard.key","args":{"keys":"ctrl+a"}}
        After each call you receive a TOOL_RESULT. When the goal is reached reply with ONLY:
        {"final":true,"summary":"what you did and what you saw"}
        Rules:
        - Start by taking a screenshot (or listing windows) and look before you click.
        - Coordinates are screen pixels; the screenshot may be scaled down, so prefer window.list
          rectangles and the foreground window title to locate things.
        - Never delete data, send messages, buy anything, change security settings, or type
          passwords unless the user explicitly asked for exactly that in the goal.
        - If an action is denied by the user, stop and explain instead of retrying.
        - Write the final summary in {{{(language == "en" ? "English" : "Persian (Farsi)")}}}.
        """;
}
