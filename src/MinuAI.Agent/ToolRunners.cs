using System.Text.Json.Nodes;

namespace MinuAI.Agent;

/// <summary>Routes a tool name to the first runner that knows it.</summary>
public sealed class CompositeTools : IToolRunner
{
    private readonly IReadOnlyList<IToolRunner> _runners;

    public CompositeTools(params IToolRunner[] runners) => _runners = runners;

    public IReadOnlyList<string> Names =>
        _runners.SelectMany(runner => runner.Names).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public Task<ToolOutcome> RunAsync(string tool, JsonObject args, CancellationToken ct)
    {
        foreach (var runner in _runners)
            if (runner.Names.Contains(tool, StringComparer.OrdinalIgnoreCase))
                return runner.RunAsync(tool, args, ct);
        return Task.FromResult(new ToolOutcome(false, "unknown_tool: " + tool));
    }
}
