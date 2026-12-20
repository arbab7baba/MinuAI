using System.Text.Json.Nodes;

namespace MinuAI.Core.Chat;

/// <summary>Result of one tool call made from inside a chat turn.</summary>
public sealed record ChatToolResult(
    bool Ok, string Text, string? ChangeId = null, string? Path = null);

/// <summary>
/// The narrow tool surface a chat turn may use. Implemented in the desktop app
/// on top of the workspace tools, so Core stays free of agent dependencies.
/// </summary>
public interface IChatTools
{
    IReadOnlyList<string> Names { get; }

    Task<ChatToolResult> RunAsync(string tool, JsonObject args, CancellationToken ct);
}
