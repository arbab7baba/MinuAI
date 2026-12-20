using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Core;
using MinuAI.Core.Gateway;

namespace MinuAI.Agent;

/// <summary>One non-streamed completion, already unwrapped from the upstream shape.</summary>
public sealed record LlmReply(
    bool Ok,
    string Text,
    string ErrorCode = "",
    string ErrorMessage = "",
    string Provider = "");

/// <summary>Everything the agent needs from a language model.</summary>
public interface IChatModel
{
    Task<LlmReply> CompleteAsync(string model, JsonArray messages, CancellationToken ct);
}

/// <summary>Talks to the same Router the gateway and chat use, without streaming.</summary>
public sealed class RouterChatModel : IChatModel
{
    private readonly Router _router;

    public RouterChatModel(Router router) => _router = router;

    public async Task<LlmReply> CompleteAsync(string model, JsonArray messages, CancellationToken ct)
    {
        var body = BuildBody(model, messages);

        var result = await _router.SendAsync(model, body, stream: false, ct);
        if (!result.Ok || result.Upstream is null)
            return new LlmReply(false, "", result.ErrorCode, result.ErrorMessage);

        using var upstream = result.Upstream;
        var raw = await upstream.Content.ReadAsStringAsync(ct);
        JsonObject? json;
        try { json = JsonNode.Parse(raw) as JsonObject; }
        catch { json = null; }

        var text = json is null ? "" : UpstreamText.Extract(result.Provider!.Protocol, json);
        if (text.Length == 0)
            return new LlmReply(false, "", "empty_response",
                "The provider returned no text.", result.Provider!.Name);
        return new LlmReply(true, text, Provider: result.Provider!.Name);
    }

    /// <summary>
    /// Clones the message array so the caller can keep using it across calls;
    /// a JsonNode may only have one parent.
    /// </summary>
    public static JsonObject BuildBody(string model, JsonArray messages) => new()
    {
        ["model"] = model,
        ["messages"] = messages.DeepClone(),
        ["stream"] = false
    };
}

/// <summary>Reads assistant text out of an OpenAI or Anthropic response body.</summary>
public static class UpstreamText
{
    public static string Extract(UpstreamProtocol protocol, JsonObject json)
    {
        if (protocol == UpstreamProtocol.Anthropic)
        {
            if (json["content"] is not JsonArray blocks) return "";
            var builder = new StringBuilder();
            foreach (var block in blocks)
                if (block is JsonObject item && item.Str("type") == "text")
                    builder.Append(item.Str("text"));
            return builder.ToString();
        }

        if (json["choices"] is JsonArray choices && choices.Count > 0 && choices[0] is JsonObject choice)
            return choice["message"] is JsonObject message ? message.Str("content") : "";
        return "";
    }
}

/// <summary>Finds the last complete JSON object that looks like an agent instruction.</summary>
public static class JsonProtocol
{
    public static JsonObject? FindObject(string text)
    {
        JsonObject? best = null;
        var opens = new Stack<int>();
        var inString = false;
        var escaped = false;

        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (ch == '\\') escaped = true;
                else if (ch == '"') inString = false;
                continue;
            }
            if (ch == '"') { inString = true; continue; }
            if (ch == '{') { opens.Push(index); continue; }
            if (ch != '}' || opens.Count == 0) continue;

            var start = opens.Pop();
            if (opens.Count != 0) continue;

            var slice = text[start..(index + 1)];
            try
            {
                if (JsonNode.Parse(slice) is JsonObject candidate &&
                    (candidate.ContainsKey("tool") || candidate.ContainsKey("final") ||
                     candidate.ContainsKey("tasks") || candidate.ContainsKey("pass")))
                    best = candidate;
            }
            catch
            {
                // not JSON; keep scanning
            }
        }
        return best;
    }
}
