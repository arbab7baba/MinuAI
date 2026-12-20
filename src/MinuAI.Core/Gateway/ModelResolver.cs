namespace MinuAI.Core.Gateway;

public sealed record ModelCandidate(Provider Provider, string ModelId);

/// <summary>Turns a requested model name into an ordered list of provider candidates.</summary>
public static class ModelResolver
{
    public static List<ModelCandidate> Resolve(AppState state, string requested)
    {
        var list = new List<ModelCandidate>();
        var name = (requested ?? "").Trim();
        if (name.Length == 0) return list;

        // "providerId/modelId" is the exact form.
        var slash = name.IndexOf('/');
        if (slash > 0)
        {
            var providerId = name[..slash];
            var modelId = name[(slash + 1)..];
            var provider = state.Provider(providerId);
            if (provider is { Enabled: true } && modelId.Length > 0)
                list.Add(new ModelCandidate(provider, modelId));
            if (list.Count > 0) return list;
        }

        // Otherwise match a model id, then a display name, across enabled providers.
        foreach (var entry in state.Models)
        {
            if (!string.Equals(entry.ModelId, name, StringComparison.OrdinalIgnoreCase)) continue;
            var provider = state.Provider(entry.ProviderId);
            if (provider is { Enabled: true }) list.Add(new ModelCandidate(provider, entry.ModelId));
        }
        if (list.Count > 0) return list;

        foreach (var entry in state.Models)
        {
            if (!string.Equals(entry.DisplayName, name, StringComparison.OrdinalIgnoreCase)) continue;
            var provider = state.Provider(entry.ProviderId);
            if (provider is { Enabled: true }) list.Add(new ModelCandidate(provider, entry.ModelId));
        }
        return list;
    }

    public static bool IsFree(AppState state, string modelId) =>
        state.Models.Any(m => string.Equals(m.ModelId, modelId, StringComparison.OrdinalIgnoreCase) && m.IsFree);

    public static IEnumerable<ModelEntry> Catalog(AppState state, bool freeOnly = false) =>
        state.Models
            .Where(m => !freeOnly || m.IsFree)
            .Where(m => state.Provider(m.ProviderId) is { Enabled: true })
            .OrderBy(m => m.ProviderId, StringComparer.Ordinal)
            .ThenBy(m => m.ModelId, StringComparer.Ordinal);
}
