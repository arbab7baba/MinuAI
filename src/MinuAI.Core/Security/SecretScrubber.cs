using System.Text.RegularExpressions;

namespace MinuAI.Core.Security;

public sealed record ScrubResult(string Text, IReadOnlyList<string> RedactedKinds)
{
    public bool HadSecrets => RedactedKinds.Count > 0;
}

/// <summary>
/// Detects and redacts common credentials (API keys, private keys, JWTs, bearer
/// tokens) before outbound text is sent to remote model providers.
/// Never logs or returns the raw secret values.
/// </summary>
public static partial class SecretScrubber
{
    private sealed record Rule(string Kind, Regex Pattern, string Replacement);

    private static readonly Rule[] Rules =
    {
        new("private_key", PrivateKeyRegex(), "[REDACTED:PRIVATE_KEY]"),
        new("bearer_token", BearerRegex(), "$1[REDACTED:BEARER_TOKEN]"),
        new("jwt", JwtRegex(), "[REDACTED:JWT]"),
        new("anthropic_key", AnthropicKeyRegex(), "[REDACTED:ANTHROPIC_KEY]"),
        new("openrouter_key", OpenRouterKeyRegex(), "[REDACTED:OPENROUTER_KEY]"),
        new("openai_key", OpenAiKeyRegex(), "[REDACTED:OPENAI_KEY]"),
        new("google_api_key", GoogleApiKeyRegex(), "[REDACTED:GOOGLE_API_KEY]"),
        new("github_token", GitHubTokenRegex(), "[REDACTED:GITHUB_TOKEN]"),
        new("slack_token", SlackTokenRegex(), "[REDACTED:SLACK_TOKEN]"),
        new("aws_access_key", AwsAccessKeyRegex(), "[REDACTED:AWS_ACCESS_KEY]")
    };

    public static ScrubResult Scrub(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return new ScrubResult(input ?? "", Array.Empty<string>());

        var text = input;
        var found = new List<string>();
        foreach (var rule in Rules)
        {
            var replaced = rule.Pattern.Replace(text, rule.Replacement);
            if (!ReferenceEquals(replaced, text) && !string.Equals(replaced, text, StringComparison.Ordinal))
            {
                text = replaced;
                if (!found.Contains(rule.Kind, StringComparer.Ordinal))
                    found.Add(rule.Kind);
            }
        }
        return new ScrubResult(text, found);
    }

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.Compiled)]
    private static partial Regex PrivateKeyRegex();

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]{20,}=*", RegexOptions.Compiled)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9\-_]{10,}\.eyJ[A-Za-z0-9\-_]{10,}\.[A-Za-z0-9\-_]{10,}\b", RegexOptions.Compiled)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"\bsk-ant-[A-Za-z0-9\-_]{20,}\b", RegexOptions.Compiled)]
    private static partial Regex AnthropicKeyRegex();

    [GeneratedRegex(@"\bsk-or-v1-[A-Za-z0-9]{20,}\b", RegexOptions.Compiled)]
    private static partial Regex OpenRouterKeyRegex();

    [GeneratedRegex(@"\bsk-(?:proj-)?[A-Za-z0-9\-_]{24,}\b", RegexOptions.Compiled)]
    private static partial Regex OpenAiKeyRegex();

    [GeneratedRegex(@"\bAIza[0-9A-Za-z\-_]{35,}\b", RegexOptions.Compiled)]
    private static partial Regex GoogleApiKeyRegex();

    [GeneratedRegex(@"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{30,}\b|\bgithub_pat_[A-Za-z0-9_]{22,}\b", RegexOptions.Compiled)]
    private static partial Regex GitHubTokenRegex();

    [GeneratedRegex(@"\bxox[baprs]-[0-9A-Za-z\-]{20,}\b", RegexOptions.Compiled)]
    private static partial Regex SlackTokenRegex();

    [GeneratedRegex(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b", RegexOptions.Compiled)]
    private static partial Regex AwsAccessKeyRegex();
}
