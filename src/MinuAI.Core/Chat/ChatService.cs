using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Core.Gateway;
using MinuAI.Core.Security;

namespace MinuAI.Core.Chat;

/// <summary>One event of a streamed chat turn.</summary>
public sealed record ChatEvent(
    string Type,
    string? Text = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    string? Provider = null,
    string? Model = null,
    long Ms = 0,
    string? MessageId = null,
    string? ConversationId = null,
    string? Title = null,
    string? Tool = null,
    string? Detail = null,
    bool? Ok = null,
    string? ChangeId = null,
    string? Path = null);

/// <summary>
/// Runs one chat turn through the same Router the gateway uses, streams the
/// upstream deltas, and stores both the user and the assistant message.
/// </summary>
public sealed class ChatService
{
    /// <summary>History size (characters) above which older turns are summarized.</summary>
    private const int CompactChars = 60_000;
    /// <summary>Newest messages always sent verbatim.</summary>
    private const int KeepRecent = 12;

    private readonly Router _router;
    private readonly ChatStore _chats;
    private readonly Store _store;

    public ChatService(Router router, ChatStore chats, Store store)
    {
        _router = router;
        _chats = chats;
        _store = store;
    }

    public async IAsyncEnumerable<ChatEvent> SendAsync(
        string conversationId,
        string model,
        string text,
        [EnumeratorCancellation] CancellationToken ct,
        string systemContext = "",
        string reasoningEffort = "",
        bool appendUser = true,
        bool persistModel = true,
        IChatTools? tools = null,
        IReadOnlyList<string>? fallbackModels = null)
    {
        var conversation = _chats.Conversation(conversationId);
        if (conversation is null)
        {
            yield return new ChatEvent("error", ErrorCode: "conversation_not_found",
                ErrorMessage: "Conversation not found.");
            yield break;
        }
        if (string.IsNullOrWhiteSpace(model))
        {
            yield return new ChatEvent("error", ErrorCode: "missing_model",
                ErrorMessage: "Choose a model first.");
            yield break;
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            yield return new ChatEvent("error", ErrorCode: "empty_message",
                ErrorMessage: "Write a message first.");
            yield break;
        }

        var title = conversation.Title;
        if (appendUser)
        {
            var userMessage = _chats.Append(conversationId, "user", text);
            if (title is "New chat" or "")
            {
                title = MakeTitle(text);
                _chats.Update(conversationId, title: title, model: persistModel ? model : null);
            }
            else if (persistModel && conversation.Model != model)
            {
                _chats.Update(conversationId, model: model);
            }
            yield return new ChatEvent("start", MessageId: userMessage.Id,
                ConversationId: conversationId, Title: title, Model: model);
        }

        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(systemContext))
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = systemContext });

        var history = _chats.Messages(conversationId)
            .Where(message => message.Role is "user" or "assistant")
            .ToList();
        var (summary, covered) = _chats.SummaryOf(conversationId);
        var coveredCount = (int)Math.Clamp(covered, 0, history.Count);
        var live = history.Skip(coveredCount).ToList();

        if (live.Sum(message => message.Content.Length) > CompactChars &&
            live.Count > KeepRecent)
        {
            var older = live.Take(live.Count - KeepRecent).ToList();
            var merged = await SummarizeAsync(model, summary, older, ct);
            if (merged is not null)
            {
                summary = merged;
                coveredCount += older.Count;
                _chats.SetSummary(conversationId, summary, coveredCount);
                live = history.Skip(coveredCount).ToList();
                yield return new ChatEvent("context", Text: older.Count.ToString(),
                    Detail: "summarized", ConversationId: conversationId, Title: title);
            }
        }

        if (summary.Length > 0)
            messages.Add(new JsonObject
            {
                ["role"] = "system",
                ["content"] = "SUMMARY OF THE EARLIER CONVERSATION:\n" + summary
            });
        var scrubbedKinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var message in live)
        {
            var scrubbed = SecretScrubber.Scrub(message.Content);
            if (scrubbed.HadSecrets)
                foreach (var kind in scrubbed.RedactedKinds)
                    scrubbedKinds.Add(kind);
            messages.Add(new JsonObject { ["role"] = message.Role, ["content"] = scrubbed.Text });
        }
        if (scrubbedKinds.Count > 0)
            _store.Log($"chat {model} scrubbed secrets: {string.Join(", ", scrubbedKinds)}");

        var toolSteps = new List<JsonObject>();
        var maxSteps = tools is null ? 0 : 6;
        for (var step = 0; ; step++)
        {
            var chain = fallbackModels is { Count: > 0 } ? fallbackModels : new[] { model };
            var started = DateTimeOffset.UtcNow;
            RouteResult result = null!;
            for (var index = 0; index < chain.Count; index++)
            {
                var candidate = chain[index];
                var body = new JsonObject
                {
                    ["model"] = candidate,
                    ["messages"] = messages.DeepClone(),
                    ["stream"] = true
                };
                if (!string.IsNullOrWhiteSpace(reasoningEffort))
                    body["reasoning_effort"] = reasoningEffort;

                started = DateTimeOffset.UtcNow;
                result = await _router.SendAsync(candidate, body, stream: true, ct);
                if (result.Ok && result.Upstream is not null) break;
                if (index + 1 < chain.Count && FallbackChain.IsRetryable(result.ErrorCode))
                {
                    // The chosen model cannot serve this turn; tell the user and
                    // try the next model in their fallback list.
                    yield return new ChatEvent("fallback", Text: candidate,
                        Detail: chain[index + 1], ErrorCode: result.ErrorCode,
                        ConversationId: conversationId, Title: title);
                    continue;
                }
                break;
            }
            if (!result.Ok || result.Upstream is null)
            {
                _store.Log($"chat {model} -> {result.ErrorCode}");
                yield return new ChatEvent("error",
                    ErrorCode: string.IsNullOrWhiteSpace(result.ErrorCode) ? "route_failed" : result.ErrorCode,
                    ErrorMessage: result.ErrorMessage,
                    ConversationId: conversationId,
                    Title: title);
                yield break;
            }

            using var upstream = result.Upstream;
            var anthropic = result.Provider!.Protocol == UpstreamProtocol.Anthropic;
            var providerName = result.Provider.Name;
            var modelId = result.ModelId;
            var builder = new StringBuilder();
            var emitted = 0;
            var promptTokens = 0;
            var completionTokens = 0;
            // With tools enabled the first characters are held back: a tool call
            // is a JSON object and must never be shown as answer text.
            var hold = tools is not null;
            string? streamError = null;
            var stored = false;
            var toolTurn = false;

            try
            {
                await using var stream = await upstream.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (true)
                {
                    var line = await reader.ReadLineAsync(ct);
                    if (line is null) break;
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    var payload = line[5..].Trim();
                    if (payload.Length == 0) continue;
                    if (payload == "[DONE]") break;

                    JsonObject? chunk;
                    try { chunk = JsonNode.Parse(payload) as JsonObject; }
                    catch { continue; }
                    if (chunk is null) continue;

                    if (chunk["error"] is JsonObject error)
                    {
                        streamError = error.Str("code");
                        if (streamError.Length == 0) streamError = error.Str("type");
                        if (streamError.Length == 0) streamError = "stream_error";
                        break;
                    }

                    if (chunk["usage"] is JsonObject usage)
                    {
                        promptTokens = usage.Int("prompt_tokens");
                        completionTokens = usage.Int("completion_tokens");
                    }

                    var piece = anthropic ? AnthropicDelta(chunk) : OpenAiDelta(chunk);
                    if (piece.Length == 0) continue;
                    builder.Append(piece);
                    if (hold)
                    {
                        var sofar = builder.ToString().TrimStart();
                        if (sofar.Length == 0) continue;
                        if (sofar[0] == '{') continue;
                        hold = false;
                        emitted = builder.Length;
                        yield return new ChatEvent("delta", Text: builder.ToString(),
                            ConversationId: conversationId, Title: title);
                        continue;
                    }
                    emitted = builder.Length;
                    yield return new ChatEvent("delta", Text: piece,
                        ConversationId: conversationId, Title: title);
                }

                var elapsed = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
                var finalText = builder.ToString();
                if (streamError is not null)
                {
                    if (finalText.Length > 0)
                    {
                        _chats.Append(conversationId, "assistant", finalText,
                            Meta(providerName, modelId, "partial", promptTokens, completionTokens, toolSteps));
                        stored = true;
                    }
                    yield return new ChatEvent("error", ErrorCode: streamError,
                        ErrorMessage: "The upstream stream stopped before it finished.",
                        Provider: providerName, Model: modelId, Ms: elapsed,
                        ConversationId: conversationId, Title: title);
                    yield break;
                }
                if (finalText.Length == 0)
                {
                    yield return new ChatEvent("error", ErrorCode: "empty_response",
                        ErrorMessage: "The provider returned an empty response.",
                        Provider: providerName, Model: modelId, Ms: elapsed,
                        ConversationId: conversationId, Title: title);
                    yield break;
                }

                if (tools is not null && step < maxSteps &&
                    TryToolCall(finalText, out var toolName, out var toolArgs))
                {
                    // The tool call is not an answer: it must never be stored as
                    // a chat message, only fed back to the model.
                    toolTurn = true;
                    yield return new ChatEvent("tool", Text: toolName, Tool: toolName,
                        Detail: DescribeArgs(toolArgs), ConversationId: conversationId, Title: title);

                    ChatToolResult outcome;
                    try
                    {
                        outcome = await tools.RunAsync(toolName, toolArgs, ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        outcome = new ChatToolResult(false,
                            "tool_error: " + ex.GetType().Name + ": " + ex.Message);
                    }

                    var preview = string.Join(" · ", (outcome.Text ?? "").Split('\n').Take(2));
                    if (preview.Length > 160) preview = preview[..160];
                    toolSteps.Add(new JsonObject
                    {
                        ["tool"] = toolName,
                        ["detail"] = DescribeArgs(toolArgs),
                        ["ok"] = outcome.Ok,
                        ["preview"] = preview
                    });

                    yield return new ChatEvent("tool-result", Text: outcome.Text, Tool: toolName,
                        Ok: outcome.Ok, ChangeId: outcome.ChangeId, Path: outcome.Path,
                        ConversationId: conversationId, Title: title);

                    var toolScrub = SecretScrubber.Scrub(outcome.Text);
                    if (toolScrub.HadSecrets)
                        _store.Log($"chat tool {toolName} scrubbed secrets: {string.Join(", ", toolScrub.RedactedKinds)}");
                    messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = finalText });
                    messages.Add(new JsonObject
                    {
                        ["role"] = "user",
                        ["content"] = "TOOL_RESULT " + toolName + " ok=" + outcome.Ok + "\n" + toolScrub.Text
                    });
                    continue;
                }

                // The held text was a normal answer: send it in one piece.
                if (emitted < builder.Length)
                    yield return new ChatEvent("delta", Text: builder.ToString()[emitted..],
                        ConversationId: conversationId, Title: title);

                var saved = _chats.Append(conversationId, "assistant", finalText,
                    Meta(providerName, modelId, "complete", promptTokens, completionTokens, toolSteps));
                stored = true;
                yield return new ChatEvent("done", Provider: providerName, Model: modelId,
                    Ms: elapsed, MessageId: saved.Id, ConversationId: conversationId, Title: title);
                yield break;
            }
            finally
            {
                // A cancelled turn (the Stop button or a closed window) keeps the
                // text received so far instead of throwing it away.
                if (!stored && !toolTurn && builder.Length > 0)
                    _chats.Append(conversationId, "assistant", builder.ToString(),
                        Meta(providerName, modelId, "partial", promptTokens, completionTokens, toolSteps));
            }
        }
    }

    /// <summary>
    /// Asks the model for a rolling summary of the older turns. Returns null when
    /// the provider fails, so the caller can keep the history unchanged.
    /// </summary>
    private async Task<string?> SummarizeAsync(
        string model, string previousSummary, List<Message> older, CancellationToken ct)
    {
        var transcript = new StringBuilder();
        foreach (var message in older)
        {
            var text = message.Content.Length <= 4000
                ? message.Content
                : message.Content[..4000] + "…";
            transcript.Append(message.Role).Append(": ").Append(text).Append('\n');
        }

        var prompt = new StringBuilder();
        if (previousSummary.Length > 0)
            prompt.Append("PREVIOUS SUMMARY:\n").Append(previousSummary).Append("\n\n");
        prompt.Append("CONVERSATION:\n").Append(transcript);

        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = false,
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "system",
                    ["content"] = "Summarize the conversation so far in at most 400 words. " +
                                  "Keep facts, decisions, file names, numbers and open questions. " +
                                  "Reply with the summary only."
                },
                new JsonObject { ["role"] = "user", ["content"] = prompt.ToString() }
            }
        };

        var result = await _router.SendAsync(model, body, stream: false, ct);
        if (!result.Ok || result.Upstream is null) return null;
        using var upstream = result.Upstream;
        var text2 = await upstream.Content.ReadAsStringAsync(ct);
        try
        {
            if (JsonNode.Parse(text2) is not JsonObject root) return null;
            var content = root["choices"]?[0]?["message"]?["content"]?.ToString();
            return string.IsNullOrWhiteSpace(content) ? null : content.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static bool TryToolCall(string text, out string tool, out JsonObject args)
    {
        tool = "";
        args = new JsonObject();
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed[0] != '{') return false;
        if (ParseObject(trimmed) is not JsonObject call) return false;
        var name = call.Str("tool").Trim();
        if (name.Length == 0) return false;
        tool = name;
        args = call["args"] as JsonObject ?? new JsonObject();
        return true;
    }

    /// <summary>Parses a JSON object, tolerating trailing text after it.</summary>
    private static JsonObject? ParseObject(string text)
    {
        try { return JsonNode.Parse(text) as JsonObject; } catch { }
        var end = text.LastIndexOf('}');
        if (end <= 0) return null;
        try { return JsonNode.Parse(text[..(end + 1)]) as JsonObject; } catch { }
        return null;
    }

    private static string DescribeArgs(JsonObject args)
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
        return text.Length <= 200 ? text : text[..200] + "…";
    }

    private static string OpenAiDelta(JsonObject chunk)
    {
        if (chunk["choices"] is not JsonArray choices || choices.Count == 0) return "";
        if (choices[0] is not JsonObject choice) return "";
        return choice["delta"] is JsonObject delta ? delta.Str("content") : "";
    }

    private static string AnthropicDelta(JsonObject chunk)
    {
        if (chunk.Str("type") != "content_block_delta") return "";
        return chunk["delta"] is JsonObject delta ? delta.Str("text") : "";
    }

    private static string Meta(
        string provider,
        string model,
        string state,
        int prompt = 0,
        int completion = 0,
        IReadOnlyList<JsonObject>? toolSteps = null)
    {
        var meta = new JsonObject
        {
            ["provider"] = provider,
            ["model"] = model,
            ["state"] = state
        };
        if (prompt > 0) meta["prompt"] = prompt;
        if (completion > 0) meta["completion"] = completion;
        if (toolSteps is { Count: > 0 })
            meta["tools"] = new JsonArray(toolSteps.Select(s => s.DeepClone()).ToArray());
        return meta.ToJsonString();
    }

    private static string MakeTitle(string text)
    {
        var compact = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return compact.Length <= 60 ? compact : compact[..57] + "…";
    }
}
