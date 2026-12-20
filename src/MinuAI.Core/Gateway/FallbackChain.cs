namespace MinuAI.Core.Gateway;

/// <summary>
/// Ordered models to try for one turn: the chosen model first, then the user's
/// fallback list. Duplicates are dropped and blank entries ignored.
/// </summary>
public static class FallbackChain
{
    public static IReadOnlyList<string> Build(string primary, string? csv)
    {
        var chain = new List<string>();
        var primaryTrimmed = (primary ?? "").Trim();
        if (primaryTrimmed.Length > 0) chain.Add(primaryTrimmed);
        foreach (var raw in (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries |
                                                          StringSplitOptions.TrimEntries))
        {
            if (raw.Length == 0) continue;
            if (chain.Contains(raw, StringComparer.OrdinalIgnoreCase)) continue;
            chain.Add(raw);
        }
        return chain;
    }

    /// <summary>
    /// True when the failure means "this model cannot serve the turn", so the
    /// next model in the chain is worth trying. A bad request or a rejected key
    /// is not retried: that is a configuration error, not an outage.
    /// </summary>
    public static bool IsRetryable(string? errorCode) => errorCode switch
    {
        "model_not_found" => true,
        "no_account" => true,
        "no_route" => true,
        "rate_limited" => true,
        "upstream_timeout" => true,
        "upstream_unreachable" => true,
        "upstream_error" => true,
        _ => false
    };
}
