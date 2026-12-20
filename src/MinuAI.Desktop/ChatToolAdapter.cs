using System.Text.Json.Nodes;
using MinuAI.Agent;
using MinuAI.Core.Chat;

namespace MinuAI.Desktop;

/// <summary>Bridges the agent's tool runner into the chat turn's narrow surface.</summary>
internal sealed class WorkspaceChatTools : IChatTools
{
    private readonly IToolRunner _runner;

    public WorkspaceChatTools(IToolRunner runner) => _runner = runner;

    public IReadOnlyList<string> Names => _runner.Names;

    public async Task<ChatToolResult> RunAsync(string tool, JsonObject args, CancellationToken ct)
    {
        var outcome = await _runner.RunAsync(tool, args, ct);
        return new ChatToolResult(outcome.Ok, outcome.Text, outcome.ChangeId, outcome.Path);
    }
}
