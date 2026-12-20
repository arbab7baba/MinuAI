using System.Text;
using System.Text.Json.Nodes;

namespace MinuAI.Core.Gateway;

/// <summary>
/// Translates between the OpenAI chat-completions shape MinuAI speaks and the
/// Anthropic messages shape an Anthropic provider expects.
/// </summary>
public static class AnthropicBridge
{
    public static JsonObject Request(JsonObject openAi, string model)
    {
        var system = new StringBuilder();
        var messages = new JsonArray();
        if (openAi["messages"] is JsonArray source)
        {
            foreach (var item in source.OfType<JsonObject>())
            {
                var role = item.Str("role");
                var content = item.Str("content");
                if (role == "system")
                {
                    if (system.Length > 0) system.Append('\n');
                    system.Append(content);
                    continue;
                }
                if (role is not ("user" or "assistant")) continue;
                messages.Add(new JsonObject { ["role"] = role, ["content"] = content });
            }
        }

        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = openAi["max_tokens"]?.GetValue<int>() ?? 4096,
            ["messages"] = messages
        };
        if (system.Length > 0) body["system"] = system.ToString();
        if (openAi["temperature"] is JsonNode temperature) body["temperature"] = temperature.DeepClone();
        if (openAi["top_p"] is JsonNode topP) body["top_p"] = topP.DeepClone();
        if (openAi["stream"]?.GetValue<bool>() == true) body["stream"] = true;
        return body;
    }

    /// <summary>Reads an Anthropic SSE stream and writes OpenAI-style SSE chunks.</summary>
    public static async Task StreamAsync(
        Stream source, Stream target, string model, CancellationToken ct)
    {
        using var reader = new StreamReader(source, Encoding.UTF8);
        await using var writer = new StreamWriter(target, new UTF8Encoding(false)) { AutoFlush = true };
        var id = "chatcmpl-" + Guid.NewGuid().ToString("n")[..12];
        var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        async Task Emit(string text) => await writer.WriteAsync(text.AsMemory(), ct);

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null) break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var payload = line[5..].Trim();
            if (payload.Length == 0) continue;

            JsonObject? chunk;
            try { chunk = JsonNode.Parse(payload) as JsonObject; }
            catch { continue; }
            if (chunk is null) continue;

            switch (chunk.Str("type"))
            {
                case "content_block_delta":
                    var text = chunk["delta"] is JsonObject delta ? delta.Str("text") : "";
                    if (text.Length > 0)
                        await Emit(Delta(id, created, model, text) + "\n\n");
                    break;
                case "message_delta":
                    if (chunk["usage"] is JsonObject usage)
                    {
                        var openAiUsage = new JsonObject
                        {
                            ["prompt_tokens"] = usage.Int("input_tokens"),
                            ["completion_tokens"] = usage.Int("output_tokens"),
                            ["total_tokens"] = usage.Int("input_tokens") + usage.Int("output_tokens")
                        };
                        await Emit(
                            Frame(new JsonObject
                            {
                                ["id"] = id,
                                ["object"] = "chat.completion.chunk",
                                ["created"] = created,
                                ["model"] = model,
                                ["choices"] = new JsonArray(),
                                ["usage"] = openAiUsage
                            }) + "\n\n");
                    }
                    break;
                case "error":
                    var message = chunk["error"] is JsonObject error ? error.Str("message") : "upstream error";
                    await Emit(
                        Frame(new JsonObject { ["error"] = new JsonObject { ["message"] = message } }) + "\n\n");
                    await Emit("data: [DONE]\n\n");
                    return;
                case "message_stop":
                    await Emit("data: [DONE]\n\n");
                    return;
            }
        }
        await Emit("data: [DONE]\n\n");
    }

    /// <summary>Converts an Anthropic JSON response into an OpenAI completion.</summary>
    public static JsonObject Response(string anthropicJson, string model)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(anthropicJson) as JsonObject; }
        catch { root = null; }

        var text = new StringBuilder();
        if (root?["content"] is JsonArray blocks)
        {
            foreach (var block in blocks.OfType<JsonObject>())
                if (block.Str("type") == "text") text.Append(block.Str("text"));
        }
        var promptTokens = root?["usage"] is JsonObject usage ? usage.Int("input_tokens") : 0;
        var completionTokens = root?["usage"] is JsonObject usage2 ? usage2.Int("output_tokens") : 0;

        return new JsonObject
        {
            ["id"] = "chatcmpl-" + Guid.NewGuid().ToString("n")[..12],
            ["object"] = "chat.completion",
            ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["model"] = model,
            ["choices"] = new JsonArray(new JsonObject
            {
                ["index"] = 0,
                ["message"] = new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = text.ToString()
                },
                ["finish_reason"] = "stop"
            }),
            ["usage"] = new JsonObject
            {
                ["prompt_tokens"] = promptTokens,
                ["completion_tokens"] = completionTokens,
                ["total_tokens"] = promptTokens + completionTokens
            }
        };
    }

    private static string Delta(string id, long created, string model, string text) =>
        Frame(new JsonObject
        {
            ["id"] = id,
            ["object"] = "chat.completion.chunk",
            ["created"] = created,
            ["model"] = model,
            ["choices"] = new JsonArray(new JsonObject
            {
                ["index"] = 0,
                ["delta"] = new JsonObject { ["content"] = text }
            })
        });

    private static string Frame(JsonObject chunk) => "data: " + chunk.ToJsonString();
}
