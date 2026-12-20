using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using MinuAI.Tools.Skills;

namespace MinuAI.Tools.Marketplace;

public sealed record MarketplaceSkill(
    string Id,
    string Name,
    string Description,
    string Instructions);

/// <summary>
/// A remote skill index: {"skills":[{"id","name","description","instructions"}]}.
/// The index is data only; installing writes a normal local skill.
/// </summary>
public sealed class MarketplaceService
{
    private const int MaxSkills = 200;
    private const int MaxInstructions = 20_000;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public async Task<(bool Ok, string Error, List<MarketplaceSkill> Skills)> IndexAsync(
        string url, string publicKey, CancellationToken ct)
    {
        if (!TryHttp(url, out var uri))
            return (false, "marketplace_url_invalid", new List<MarketplaceSkill>());
        string text;
        try
        {
            text = await Http.GetStringAsync(uri, ct);
        }
        catch (Exception ex)
        {
            return (false, "marketplace_unreachable: " + ex.Message, new List<MarketplaceSkill>());
        }

        JsonObject? root;
        try { root = JsonNode.Parse(text) as JsonObject; }
        catch { root = null; }
        if (root?["skills"] is not JsonArray items)
            return (false, "marketplace_index_invalid", new List<MarketplaceSkill>());

        var skills = new List<MarketplaceSkill>();
        foreach (var item in items.OfType<JsonObject>().Take(MaxSkills))
        {
            var id = item["id"]?.ToString().Trim() ?? "";
            var name = item["name"]?.ToString().Trim() ?? "";
            var instructions = item["instructions"]?.ToString() ?? "";
            if (id.Length == 0 || name.Length == 0 || instructions.Length == 0) continue;
            if (instructions.Length > MaxInstructions) continue;
            skills.Add(new MarketplaceSkill(id, name,
                item["description"]?.ToString() ?? "", instructions));
        }

        // When a key is configured the index must carry a valid signature over
        // the canonical list; an unsigned or altered index is rejected.
        if (!string.IsNullOrWhiteSpace(publicKey))
        {
            var signature = root["signature"]?.ToString() ?? "";
            if (signature.Length == 0 || !Verify(publicKey, Canonical(skills), signature))
                return (false, "marketplace_signature_invalid", new List<MarketplaceSkill>());
        }
        return (true, "", skills);
    }

    public async Task<(bool Ok, string Error, Skill? Skill)> InstallAsync(
        string url, string publicKey, string id, SkillStore store, CancellationToken ct)
    {
        var index = await IndexAsync(url, publicKey, ct);
        if (!index.Ok) return (false, index.Error, null);
        var entry = index.Skills.FirstOrDefault(skill =>
            string.Equals(skill.Id, id, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return (false, "marketplace_skill_not_found", null);
        var created = store.Create(entry.Name, entry.Description, entry.Instructions);
        return (true, "", created);
    }

    /// <summary>id\nname\nsha256(instructions) per skill, in index order.</summary>
    public static string Canonical(IEnumerable<MarketplaceSkill> skills)
    {
        var builder = new StringBuilder();
        foreach (var skill in skills)
        {
            var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(skill.Instructions))).ToLowerInvariant();
            builder.Append(skill.Id).Append('\n')
                .Append(skill.Name).Append('\n')
                .Append(hash).Append('\n');
        }
        return builder.ToString();
    }

    private static bool Verify(string publicKey, string payload, string signature)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey.Trim()), out _);
            return rsa.VerifyData(Encoding.UTF8.GetBytes(payload),
                Convert.FromBase64String(signature), HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryHttp(string value, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) return false;
        uri = parsed;
        return true;
    }
}
