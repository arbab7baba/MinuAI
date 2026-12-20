namespace MinuAI.Core.Providers;

/// <summary>
/// Known upstream endpoints. Every URL here is the vendor's public API base,
/// as listed in the project prompt; nothing is invented.
/// </summary>
public sealed record ProviderPreset(
    string Id,
    string Name,
    string BaseUrl,
    UpstreamProtocol Protocol,
    string Note);

public static class ProviderPresets
{
    public static readonly IReadOnlyList<ProviderPreset> All = new[]
    {
        new ProviderPreset("openai", "OpenAI", "https://api.openai.com/v1",
            UpstreamProtocol.OpenAi, "Needs a key. The ChatGPT product itself has no public API."),
        new ProviderPreset("anthropic", "Anthropic (Claude)", "https://api.anthropic.com/v1",
            UpstreamProtocol.Anthropic, "Needs a key. Claude Code can use MinuAI's compatible base URL."),
        new ProviderPreset("gemini", "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai",
            UpstreamProtocol.OpenAi, "Needs a key. OpenAI-compatible endpoint."),
        new ProviderPreset("deepseek", "DeepSeek", "https://api.deepseek.com/v1",
            UpstreamProtocol.OpenAi, "Needs a key."),
        new ProviderPreset("openrouter", "OpenRouter", "https://openrouter.ai/api/v1",
            UpstreamProtocol.OpenAi, "Needs a key. Aggregator; also the source of the free-model catalog."),
        new ProviderPreset("groq", "Groq", "https://api.groq.com/openai/v1",
            UpstreamProtocol.OpenAi, "Needs a key."),
        new ProviderPreset("mistral", "Mistral", "https://api.mistral.ai/v1",
            UpstreamProtocol.OpenAi, "Needs a key."),
        new ProviderPreset("xai", "xAI", "https://api.x.ai/v1",
            UpstreamProtocol.OpenAi, "Needs a key."),
        new ProviderPreset("together", "Together", "https://api.together.xyz/v1",
            UpstreamProtocol.OpenAi, "Needs a key."),
        new ProviderPreset("fireworks", "Fireworks", "https://api.fireworks.ai/inference/v1",
            UpstreamProtocol.OpenAi, "Needs a key."),
        new ProviderPreset("cerebras", "Cerebras", "https://api.cerebras.ai/v1",
            UpstreamProtocol.OpenAi, "Needs a key."),
        new ProviderPreset("perplexity", "Perplexity", "https://api.perplexity.ai",
            UpstreamProtocol.OpenAi, "Needs a key. Answers usually include citations."),
        new ProviderPreset("custom", "Custom (OpenAI-compatible)", "", UpstreamProtocol.OpenAi,
            "Any endpoint that speaks the OpenAI chat-completions protocol.")
    };

    public static ProviderPreset? Find(string id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
