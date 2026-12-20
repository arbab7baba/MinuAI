using System.Text.Json.Nodes;

namespace MinuAI.Core.Gateway;

public static class Json
{
    public static string Str(this JsonNode? node, string key, string fallback = "") =>
        node is JsonObject obj && obj[key] is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : fallback;

    public static int Int(this JsonNode? node, string key, int fallback = 0) =>
        node is JsonObject obj && obj[key] is JsonValue value && value.TryGetValue<int>(out var number)
            ? number
            : fallback;

    public static bool Bool(this JsonNode? node, string key, bool fallback = false) =>
        node is JsonObject obj && obj[key] is JsonValue value && value.TryGetValue<bool>(out var flag)
            ? flag
            : fallback;
}
