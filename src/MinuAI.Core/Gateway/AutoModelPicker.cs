namespace MinuAI.Core.Gateway;

/// <summary>
/// Chooses a model for the "auto" setting by scoring the configured catalog
/// against the prompt. It is deliberately a transparent heuristic: every point
/// comes from a name or flag the user can see, so the choice can be explained.
/// </summary>
public static class AutoModelPicker
{
    public const string AutoId = "auto";

    public static bool IsAuto(string? model) =>
        string.IsNullOrWhiteSpace(model) ||
        model.Trim().Equals(AutoId, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the best model id for this prompt, or "" when no model is configured.
    /// </summary>
    /// <param name="task">"chat", "cowork" or "computer".</param>
    public static string Pick(AppState state, string prompt, bool hasImage = false,
        string task = "chat")
    {
        var catalog = ModelResolver.Catalog(state).ToList();
        if (catalog.Count == 0) return "";

        var text = prompt ?? "";
        var lower = text.ToLowerInvariant();
        var code = LooksLikeCode(lower);
        var complex = text.Length > 700 || code || HasAny(lower, ComplexWords);
        var simple = text.Length <= 220 && !code && !complex;
        var longContext = text.Length > 4000;

        string best = "";
        var bestScore = int.MinValue;
        foreach (var entry in catalog)
        {
            var name = (entry.ModelId + " " + entry.DisplayName).ToLowerInvariant();
            var score = 0;

            if (hasImage && HasAny(name, VisionWords)) score += 60;
            if (code && HasAny(name, CodeWords)) score += 45;
            if (complex && HasAny(name, ReasonWords)) score += 30;
            if (simple && HasAny(name, FastWords)) score += 25;
            if (longContext && HasAny(name, BigWords)) score += 20;
            if (task == "cowork" && HasAny(name, CodeWords)) score += 15;
            if (task == "computer" && HasAny(name, VisionWords)) score += 15;
            if (entry.IsFree) score += 6;

            // A provider with a working account is always preferable.
            var provider = state.Provider(entry.ProviderId);
            if (provider is not null && state.UsableAccounts(provider).Any()) score += 8;

            if (score > bestScore)
            {
                bestScore = score;
                best = entry.ModelId;
            }
        }
        return best;
    }

    private static readonly string[] VisionWords =
        ["vision", "-vl", "vl-", "4o", "omni", "gemini", "llava", "pixtral", "multimodal"];

    private static readonly string[] CodeWords =
        ["coder", "codex", "code", "devstral", "starcoder", "deepseek-coder", "qwen2.5-coder"];

    private static readonly string[] ReasonWords =
        ["reason", "thinking", "think", "o1", "o3", "o4", "r1", "-pro", "opus", "max"];

    private static readonly string[] FastWords =
        ["mini", "flash", "haiku", "turbo", "lite", "small", "instant", "8b", "7b", "3b", "nano"];

    private static readonly string[] BigWords =
        ["pro", "max", "opus", "sonnet", "large", "70b", "72b", "235b", "405b", "gpt-5"];

    private static readonly string[] ComplexWords =
        ["analy", "refactor", "debug", "architect", "prove", "step by step",
         "تحلیل", "بازنویسی", "اشکال‌زدایی", "معماری", "اثبات", "گام به گام"];

    private static bool HasAny(string haystack, string[] needles)
    {
        foreach (var needle in needles)
            if (haystack.Contains(needle, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool LooksLikeCode(string lower) =>
        lower.Contains("```") || lower.Contains("function ") || lower.Contains("class ") ||
        lower.Contains("select ") || lower.Contains("def ") || lower.Contains("<html") ||
        lower.Contains("c#") || lower.Contains("csharp") || lower.Contains("javascript") ||
        lower.Contains("python") || lower.Contains("کد ") || lower.Contains("برنامه‌نویسی");
}
