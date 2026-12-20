using System.Security.Cryptography;
using System.Text;

namespace MinuAI.Core.Licensing;

/// <summary>One license the seller has handed out. Only the key hash is stored.</summary>
public sealed class LicenseRecord
{
    public string Id { get; set; } = "lic_" + Guid.NewGuid().ToString("n")[..12];
    public string KeyHash { get; set; } = "";
    /// <summary>The last group of the key, for support and the admin list.</summary>
    public string KeyHint { get; set; } = "";
    public string Customer { get; set; } = "";
    public string Email { get; set; } = "";
    public int Seats { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAt { get; set; }
    public bool Revoked { get; set; }
    public List<string> Machines { get; set; } = new();
    public List<string> Features { get; set; } = new() { "*" };
}

/// <summary>The human form of a key: <c>MINU-XXXX-XXXX-XXXX-XXXX</c>.</summary>
public static class LicenseKeyFormat
{
    public const string Prefix = "MINU";
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 16;
    private const int Group = 4;

    public static string NewKey()
    {
        var chars = new char[Length];
        for (var i = 0; i < Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return Format(new string(chars));
    }

    /// <summary>Uppercase letters and digits only, without the MINU prefix.</summary>
    public static string Normalize(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        var raw = new StringBuilder(key.Length);
        foreach (var ch in key)
        {
            if (!char.IsLetterOrDigit(ch)) continue;
            raw.Append(char.ToUpperInvariant(ch));
        }
        var text = raw.ToString();
        if (text.StartsWith(Prefix, StringComparison.Ordinal) && text.Length > Prefix.Length)
            text = text[Prefix.Length..];

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            var mapped = ch;
            if (mapped is 'I' or 'L') mapped = '1';
            else if (mapped == 'O') mapped = '0';
            builder.Append(mapped);
        }
        return builder.ToString();
    }

    public static string Format(string normalized)
    {
        var groups = new List<string>();
        for (var i = 0; i < normalized.Length; i += Group)
            groups.Add(normalized.Substring(i, Math.Min(Group, normalized.Length - i)));
        return Prefix + "-" + string.Join('-', groups);
    }

    public static string Hash(string? key)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(key)));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string Hint(string key)
    {
        var normalized = Normalize(key);
        return normalized.Length >= 4 ? normalized[^4..] : normalized;
    }
}
