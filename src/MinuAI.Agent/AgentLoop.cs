using System.Diagnostics;
using System.Text.Json.Nodes;
using MinuAI.Core.Gateway;

namespace MinuAI.Agent;

public sealed record AgentStep(
    int Index,
    string Tool,
    string Args,
    string Result,
    bool Ok,
    long Ms);

public sealed record AgentOutcome(
    bool Ok,
    string Summary,
    string Acceptance,
    string Error,
    IReadOnlyList<AgentStep> Steps);

/// <summary>Anything the agent loop can call by name.</summary>
public interface IToolRunner
{
    IReadOnlyList<string> Names { get; }

    Task<ToolOutcome> RunAsync(string tool, JsonObject args, CancellationToken ct);
}

/// <summary>
/// The real agent loop: ask the model, run the tool it asks for, feed the result
/// back, repeat until it answers with a final block or the step budget runs out.
/// </summary>
public sealed class AgentLoop
{
    private readonly IChatModel _model;
    private readonly IToolRunner _tools;

    public AgentLoop(IChatModel model, IToolRunner tools)
    {
        _model = model;
        _tools = tools;
    }

    public int MaxSteps { get; init; } = 8;

    /// <summary>Called after every tool call so callers can stream progress.</summary>
    public Action<AgentStep>? StepCompleted { get; init; }

    public async Task<AgentOutcome> RunAsync(
        string model, string systemPrompt, string task, CancellationToken ct)
    {
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = systemPrompt },
            new JsonObject { ["role"] = "user", ["content"] = task }
        };
        var steps = new List<AgentStep>();

        for (var index = 0; index < MaxSteps; index++)
        {
            ct.ThrowIfCancellationRequested();
            var reply = await _model.CompleteAsync(model, messages, ct);
            if (!reply.Ok)
                return new AgentOutcome(false, "", "",
                    string.IsNullOrWhiteSpace(reply.ErrorCode) ? "model_failed" : reply.ErrorCode,
                    steps);

            var call = JsonProtocol.FindObject(reply.Text);
            if (call is null)
                return new AgentOutcome(true, reply.Text.Trim(), "", "", steps);

            if (call.Bool("final") || call.Str("type") == "final")
                return new AgentOutcome(true, call.Str("summary"), call.Str("acceptance"), "", steps);

            var tool = call.Str("tool");
            if (tool.Length == 0)
                return new AgentOutcome(true, reply.Text.Trim(), "", "", steps);

            var args = call["args"] as JsonObject ?? new JsonObject();
            var started = Stopwatch.StartNew();
            var outcome = await _tools.RunAsync(tool, args, ct);
            var step = new AgentStep(index, tool, Describe(args), outcome.Text, outcome.Ok,
                started.ElapsedMilliseconds);
            steps.Add(step);
            StepCompleted?.Invoke(step);

            messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = reply.Text });
            var resultText = "TOOL_RESULT " + tool + " ok=" + outcome.Ok + "\n" + outcome.Text;
            messages.Add(new JsonObject
            {
                ["role"] = "user",
                ["content"] = outcome.ImageDataUrl is null
                    ? resultText
                    : new JsonArray
                    {
                        new JsonObject { ["type"] = "text", ["text"] = resultText },
                        new JsonObject
                        {
                            ["type"] = "image_url",
                            ["image_url"] = new JsonObject { ["url"] = outcome.ImageDataUrl }
                        }
                    }
            });
        }

        return new AgentOutcome(false, "", "", "max_steps", steps);
    }

    private static string Describe(JsonObject args)
    {
        var copy = new JsonObject();
        foreach (var pair in args)
        {
            if (pair.Key == "content")
                copy["content"] = $"({pair.Value?.ToString().Length ?? 0} chars)";
            else
                copy[pair.Key] = pair.Value?.DeepClone();
        }
        var text = copy.ToJsonString();
        return text.Length <= 300 ? text : text[..300] + "…";
    }
}
